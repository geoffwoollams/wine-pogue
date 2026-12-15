// Panels and controls: how each measures, arranges and draws itself. Controls with a template (from a style or
// the app's XAML) show it; without one they draw the phone's own look.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using WinePogue.Phone;

namespace System.Windows.Controls
{
    public abstract partial class Panel : FrameworkElement
    {
        UIElementCollection children;
        protected Panel() { }
        public UIElementCollection Children => children ??= new UIElementCollection(this);
        internal override IEnumerable<UIElement> VisualChildren => children != null ? children.Items : (IEnumerable<UIElement>)Array.Empty<UIElement>();
        internal override void Render(DrawingContext dc) => dc.Fill(new Rect(0, 0, renderSize.Width, renderSize.Height), Background);
        internal override bool HitsSelf() => Background != null;
    }

    public partial class Grid : Panel
    {
        RowDefinitionCollection rows; ColumnDefinitionCollection cols;
        double[] rowH = { }, colW = { }, rowY = { }, colX = { };
        public Grid() { }
        public RowDefinitionCollection RowDefinitions => rows ??= new RowDefinitionCollection { Owner = this };
        public ColumnDefinitionCollection ColumnDefinitions => cols ??= new ColumnDefinitionCollection { Owner = this };

        static int Clamp(int v, int n) => Math.Max(0, Math.Min(v, n - 1));

        /* the sizes of rows (or columns): pixels as given, Auto as the children's, stars share what is left */
        static double[] Sizes(IList<GridLength> defs, IList<(double min, double max)> limits, double total, Func<int, double> autoSize, bool measuring)
        {
            int n = defs.Count;
            var s = new double[n];
            double used = 0, stars = 0;
            for (int i = 0; i < n; i++)
            {
                var d = defs[i];
                if (d.IsAbsolute) s[i] = d.Value;
                else if (d.IsAuto || (measuring && double.IsInfinity(total))) s[i] = autoSize(i);
                else { stars += d.Value; continue; }
                s[i] = Math.Max(limits[i].min, Math.Min(s[i], limits[i].max));
                used += s[i];
            }
            if (stars > 0)
            {
                double left = double.IsInfinity(total) ? 0 : Math.Max(0, total - used);
                for (int i = 0; i < n; i++)
                    if (defs[i].IsStar && !(measuring && double.IsInfinity(total)))
                        s[i] = Math.Max(limits[i].min, Math.Min(left * defs[i].Value / stars, limits[i].max));
            }
            return s;
        }

        List<GridLength> RowDefs(out List<(double, double)> lim)
        {
            lim = new List<(double, double)>();
            var l = new List<GridLength>();
            if (rows == null || rows.Count == 0) { l.Add(new GridLength(1, GridUnitType.Star)); lim.Add((0, double.PositiveInfinity)); return l; }
            foreach (var r in rows) { l.Add(r.Height); lim.Add((r.MinHeight, r.MaxHeight)); }
            return l;
        }
        List<GridLength> ColDefs(out List<(double, double)> lim)
        {
            lim = new List<(double, double)>();
            var l = new List<GridLength>();
            if (cols == null || cols.Count == 0) { l.Add(new GridLength(1, GridUnitType.Star)); lim.Add((0, double.PositiveInfinity)); return l; }
            foreach (var c in cols) { l.Add(c.Width); lim.Add((c.MinWidth, c.MaxWidth)); }
            return l;
        }

        protected sealed override Size MeasureOverride(Size constraint)
        {
            var rd = RowDefs(out var rl); var cd = ColDefs(out var cl);
            int nr = rd.Count, nc = cd.Count;
            var kids = Children.Items;
            // children first, in what their cells could give (a star or auto cell: everything)
            foreach (var c in kids)
            {
                var fe = c as FrameworkElement;
                int r = fe != null ? Clamp(GetRow(fe), nr) : 0, col = fe != null ? Clamp(GetColumn(fe), nc) : 0;
                int rs = fe != null ? Math.Max(1, GetRowSpan(fe)) : 1, cs = fe != null ? Math.Max(1, GetColumnSpan(fe)) : 1;
                double w = 0, h = 0;
                for (int i = col; i < Math.Min(nc, col + cs); i++) w += cd[i].IsAbsolute ? cd[i].Value : cd[i].IsStar && !double.IsInfinity(constraint.Width) ? constraint.Width : double.PositiveInfinity;
                for (int i = r; i < Math.Min(nr, r + rs); i++) h += rd[i].IsAbsolute ? rd[i].Value : rd[i].IsStar && !double.IsInfinity(constraint.Height) ? constraint.Height : double.PositiveInfinity;
                c.Measure(new Size(Math.Min(w, constraint.Width), Math.Min(h, constraint.Height)));
            }
            double Auto(bool row, int i)
            {
                double m = 0;
                foreach (var c in kids)
                {
                    var fe = c as FrameworkElement;
                    int at = fe == null ? 0 : row ? Clamp(GetRow(fe), nr) : Clamp(GetColumn(fe), nc);
                    int span = fe == null ? 1 : row ? GetRowSpan(fe) : GetColumnSpan(fe);
                    if (at == i && span <= 1) m = Math.Max(m, row ? c.DesiredSize.Height : c.DesiredSize.Width);
                }
                return m;
            }
            var hs = Sizes(rd, rl, constraint.Height, i => Auto(true, i), true);
            var ws = Sizes(cd, cl, constraint.Width, i => Auto(false, i), true);
            // stars measured as their children want when the grid is free to size (sum of the largest)
            double W = 0, H = 0;
            for (int i = 0; i < nc; i++) W += cd[i].IsStar && double.IsInfinity(constraint.Width) ? Auto(false, i) : ws[i];
            for (int i = 0; i < nr; i++) H += rd[i].IsStar && double.IsInfinity(constraint.Height) ? Auto(true, i) : hs[i];
            if (!double.IsInfinity(constraint.Width) && cd.Any(d => d.IsStar)) W = Math.Max(W, Math.Min(constraint.Width, kids.Count == 0 ? 0 : kids.Max(k => k.DesiredSize.Width)));
            if (!double.IsInfinity(constraint.Height) && rd.Any(d => d.IsStar)) H = Math.Max(H, Math.Min(constraint.Height, kids.Count == 0 ? 0 : kids.Max(k => k.DesiredSize.Height)));
            return new Size(W, H);
        }

        protected sealed override Size ArrangeOverride(Size arrangeSize)
        {
            var rd = RowDefs(out var rl); var cd = ColDefs(out var cl);
            int nr = rd.Count, nc = cd.Count;
            var kids = Children.Items;
            double Auto(bool row, int i)
            {
                double m = 0;
                foreach (var c in kids)
                {
                    var fe = c as FrameworkElement;
                    int at = fe == null ? 0 : row ? Clamp(GetRow(fe), nr) : Clamp(GetColumn(fe), nc);
                    int span = fe == null ? 1 : row ? GetRowSpan(fe) : GetColumnSpan(fe);
                    if (at == i && span <= 1) m = Math.Max(m, row ? c.DesiredSize.Height : c.DesiredSize.Width);
                }
                return m;
            }
            rowH = Sizes(rd, rl, arrangeSize.Height, i => Auto(true, i), false);
            colW = Sizes(cd, cl, arrangeSize.Width, i => Auto(false, i), false);
            rowY = new double[nr + 1]; colX = new double[nc + 1];
            for (int i = 0; i < nr; i++) rowY[i + 1] = rowY[i] + rowH[i];
            for (int i = 0; i < nc; i++) colX[i + 1] = colX[i] + colW[i];
            if (rows != null) for (int i = 0; i < rows.Count && i < nr; i++) rows[i].Actual = rowH[i];
            if (cols != null) for (int i = 0; i < cols.Count && i < nc; i++) cols[i].Actual = colW[i];
            foreach (var c in kids)
            {
                var fe = c as FrameworkElement;
                int r = fe != null ? Clamp(GetRow(fe), nr) : 0, col = fe != null ? Clamp(GetColumn(fe), nc) : 0;
                int r2 = Math.Min(nr, r + (fe != null ? Math.Max(1, GetRowSpan(fe)) : 1)), c2 = Math.Min(nc, col + (fe != null ? Math.Max(1, GetColumnSpan(fe)) : 1));
                c.Arrange(new Rect(colX[col], rowY[r], colX[c2] - colX[col], rowY[r2] - rowY[r]));
            }
            return arrangeSize;
        }
    }

    public sealed partial class RowDefinition : DependencyObject
    {
        internal double Actual;
        public RowDefinition() { }
        public double ActualHeight => Actual;
    }
    public sealed partial class ColumnDefinition : DependencyObject
    {
        internal double Actual;
        public ColumnDefinition() { }
        public double ActualWidth => Actual;
    }

    public partial class Canvas : Panel
    {
        public Canvas() { }
        protected sealed override Size MeasureOverride(Size constraint)
        {
            foreach (var c in Children.Items) c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return new Size(0, 0);
        }
        protected sealed override Size ArrangeOverride(Size arrangeSize)
        {
            foreach (var c in Children.Items)
            {
                double x = GetLeft(c), y = GetTop(c);
                c.Arrange(new Rect(double.IsNaN(x) ? 0 : x, double.IsNaN(y) ? 0 : y, c.DesiredSize.Width, c.DesiredSize.Height));
            }
            return arrangeSize;
        }
        internal override UIElement HitTest(Point p, Matrix parentToScreen, Point screen) => base.HitTest(p, parentToScreen, screen);
    }

    public partial class StackPanel : Panel
    {
        public StackPanel() { }
        protected sealed override Size MeasureOverride(Size constraint)
        {
            bool h = Orientation == Orientation.Horizontal;
            var avail = h ? new Size(double.PositiveInfinity, constraint.Height) : new Size(constraint.Width, double.PositiveInfinity);
            double along = 0, across = 0;
            foreach (var c in Children.Items)
            {
                c.Measure(avail);
                along += h ? c.DesiredSize.Width : c.DesiredSize.Height;
                across = Math.Max(across, h ? c.DesiredSize.Height : c.DesiredSize.Width);
            }
            return h ? new Size(along, across) : new Size(across, along);
        }
        protected sealed override Size ArrangeOverride(Size arrangeSize)
        {
            bool h = Orientation == Orientation.Horizontal;
            double at = 0;
            foreach (var c in Children.Items)
            {
                if (h) { c.Arrange(new Rect(at, 0, c.DesiredSize.Width, arrangeSize.Height)); at += c.DesiredSize.Width; }
                else { c.Arrange(new Rect(0, at, arrangeSize.Width, c.DesiredSize.Height)); at += c.DesiredSize.Height; }
            }
            return arrangeSize;
        }
    }

    public sealed partial class Border : FrameworkElement
    {
        UIElement child;
        public Border() { }
        public UIElement Child
        {
            get => child;
            set
            {
                if (child == value) return;
                child?.SetVisualParent(null);
                child = value;
                child?.SetVisualParent(this);
                InvalidateMeasure();
            }
        }
        internal override IEnumerable<UIElement> VisualChildren => child != null ? new[] { child } : Array.Empty<UIElement>();
        Thickness Inner() { var b = BorderThickness; var p = Padding; return new Thickness(b.Left + p.Left, b.Top + p.Top, b.Right + p.Right, b.Bottom + p.Bottom); }
        protected override Size MeasureOverride(Size availableSize)
        {
            var t = Inner();
            double w = t.Left + t.Right, h = t.Top + t.Bottom;
            if (child == null) return new Size(w, h);
            child.Measure(new Size(Math.Max(0, availableSize.Width - w), Math.Max(0, availableSize.Height - h)));
            return new Size(child.DesiredSize.Width + w, child.DesiredSize.Height + h);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            var t = Inner();
            child?.Arrange(new Rect(t.Left, t.Top, Math.Max(0, finalSize.Width - t.Left - t.Right), Math.Max(0, finalSize.Height - t.Top - t.Bottom)));
            return finalSize;
        }
        internal override void Render(DrawingContext dc)
        {
            var r = new Rect(0, 0, renderSize.Width, renderSize.Height);
            var b = BorderThickness;
            dc.Fill(new Rect(b.Left, b.Top, Math.Max(0, r.Width - b.Left - b.Right), Math.Max(0, r.Height - b.Top - b.Bottom)), Background);
            dc.Frame(r, b, BorderBrush);
        }
        internal override bool HitsSelf() => Background != null || BorderBrush != null;
    }

    public abstract partial class Control : FrameworkElement
    {
        internal UIElement TemplateRoot;
        ControlTemplate applied;
        bool templateApplied;
        /* the look is made again at the next layout (new content of a control without a template) */
        internal void ResetTemplate() { templateApplied = false; InvalidateMeasure(); }
        protected Control() { }

        internal override IEnumerable<UIElement> VisualChildren => TemplateRoot != null ? new[] { TemplateRoot } : Array.Empty<UIElement>();

        public bool ApplyTemplate()
        {
            var t = Template;
            if (templateApplied && t == applied) return false;
            templateApplied = true;
            applied = t;
            TemplateRoot?.SetVisualParent(null);
            TemplateRoot = null;
            if (t != null)
            {
                TemplateRoot = t.Build(this) as UIElement;
                TemplateRoot?.SetVisualParent(this);
            }
            else TemplateRoot = DefaultLook();
            if (TemplateRoot != null && TemplateRoot.VisualParent != this) TemplateRoot.SetVisualParent(this);
            try { OnApplyTemplate(); } catch (Exception e) { if (!Application.ReportUnhandled(e)) throw; }
            InvalidateMeasure();
            return true;
        }
        internal override void ApplyTemplateIfAny() => ApplyTemplate();
        /* the visual tree of a control without a template */
        internal virtual UIElement DefaultLook() => null;

        protected DependencyObject GetTemplateChild(string childName)
            => TemplateRoot is FrameworkElement fe ? (fe.Names != null && fe.Names.TryGet(childName, out var o) ? o as DependencyObject : fe.FindName(childName) as DependencyObject) : null;

        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == TemplateProperty) InvalidateMeasure();
            if (dp == IsEnabledProperty) Events.Raise(this, "IsEnabledChanged", this, new DependencyPropertyChangedEventArgs(dp, oldValue, newValue));
        }

        internal override void Render(DrawingContext dc)
        {
            if (TemplateRoot == null) dc.Fill(new Rect(0, 0, renderSize.Width, renderSize.Height), Background);
        }
        internal override bool HitsSelf() => TemplateRoot == null && Background != null;

        public bool Focus() { if (!IsEnabled) return false; Focused.Set(this); return true; }

        // what the input dispatch calls before the element's handlers
        internal void Dispatch(string name, RoutedEventArgs e)
        {
            switch (name)
            {
                case "MouseLeftButtonDown": OnMouseLeftButtonDown((Input.MouseButtonEventArgs)e); break;
                case "MouseLeftButtonUp": OnMouseLeftButtonUp((Input.MouseButtonEventArgs)e); break;
                case "MouseMove": OnMouseMove((Input.MouseEventArgs)e); break;
                case "MouseEnter": OnMouseEnter((Input.MouseEventArgs)e); break;
                case "MouseLeave": OnMouseLeave((Input.MouseEventArgs)e); break;
                case "LostMouseCapture": OnLostMouseCapture((Input.MouseEventArgs)e); break;
                case "KeyDown": OnKeyDown((Input.KeyEventArgs)e); break;
                case "KeyUp": OnKeyUp((Input.KeyEventArgs)e); break;
                case "GotFocus": OnGotFocus(e); break;
                case "LostFocus": OnLostFocus(e); break;
                case "TextInput": OnTextInput((Input.TextCompositionEventArgs)e); break;
                case "ManipulationStarted": OnManipulationStarted((Input.ManipulationStartedEventArgs)e); break;
                case "ManipulationDelta": OnManipulationDelta((Input.ManipulationDeltaEventArgs)e); break;
                case "ManipulationCompleted": OnManipulationCompleted((Input.ManipulationCompletedEventArgs)e); break;
                case "Tap": OnTap((Input.GestureEventArgs)e); break;
                case "DoubleTap": OnDoubleTap((Input.GestureEventArgs)e); break;
                case "Hold": OnHold((Input.GestureEventArgs)e); break;
            }
        }
        protected virtual void OnMouseMove(Input.MouseEventArgs e) { }
        protected virtual void OnMouseEnter(Input.MouseEventArgs e) { }
        protected virtual void OnMouseLeave(Input.MouseEventArgs e) { }
        protected virtual void OnMouseLeftButtonDown(Input.MouseButtonEventArgs e) { }
        protected virtual void OnMouseLeftButtonUp(Input.MouseButtonEventArgs e) { }
        protected virtual void OnMouseRightButtonDown(Input.MouseButtonEventArgs e) { }
        protected virtual void OnMouseRightButtonUp(Input.MouseButtonEventArgs e) { }
        protected virtual void OnMouseWheel(Input.MouseWheelEventArgs e) { }
        protected virtual void OnKeyUp(Input.KeyEventArgs e) { }
        protected virtual void OnKeyDown(Input.KeyEventArgs e) { }
        protected virtual void OnGotFocus(RoutedEventArgs e) { }
        protected virtual void OnLostFocus(RoutedEventArgs e) { }
        protected virtual void OnLostMouseCapture(Input.MouseEventArgs e) { }
        protected virtual void OnTextInput(Input.TextCompositionEventArgs e) { }
        protected virtual void OnTextInputStart(Input.TextCompositionEventArgs e) { }
        protected virtual void OnTextInputUpdate(Input.TextCompositionEventArgs e) { }
        protected virtual void OnDragEnter(DragEventArgs e) { }
        protected virtual void OnDragLeave(DragEventArgs e) { }
        protected virtual void OnDragOver(DragEventArgs e) { }
        protected virtual void OnDrop(DragEventArgs e) { }
        protected virtual void OnManipulationStarted(Input.ManipulationStartedEventArgs e) { }
        protected virtual void OnManipulationDelta(Input.ManipulationDeltaEventArgs e) { }
        protected virtual void OnManipulationCompleted(Input.ManipulationCompletedEventArgs e) { }
        protected virtual void OnTap(Input.GestureEventArgs e) { }
        protected virtual void OnDoubleTap(Input.GestureEventArgs e) { }
        protected virtual void OnHold(Input.GestureEventArgs e) { }
    }

    public partial class ContentControl : Control
    {
        public ContentControl() { }
        protected virtual void OnContentChanged(object oldContent, object newContent) { }
        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == ContentProperty)
            {
                if (oldValue is UIElement o && o.VisualParent is ContentPresenter cp) cp.Drop(o);
                if (Template == null) ResetTemplate();
                else Presenters(this);
                OnContentChanged(oldValue, newValue);
            }
        }
        /* the presenters of its template show the new content */
        void Presenters(UIElement e)
        {
            foreach (var c in e.VisualChildren)
            {
                if (c is ContentPresenter p && p.TemplatedParent == this) p.InvalidateMeasure();
                Presenters(c);
            }
        }
        /* without a template: the content itself in a presenter */
        internal override UIElement DefaultLook()
        {
            var p = new ContentPresenter { Holder = this };
            p.Content = Content;
            p.ContentTemplate = ContentTemplate;
            p.Margin = Padding;
            p.HorizontalAlignment = HorizontalContentAlignment;
            p.VerticalAlignment = VerticalContentAlignment;
            return p;
        }
    }

    public partial class ContentPresenter : FrameworkElement
    {
        UIElement shown;
        internal ContentControl Holder;
        public ContentPresenter() { }

        internal void Drop(UIElement o) { if (shown == o) { shown.SetVisualParent(null); shown = null; InvalidateMeasure(); } }

        internal override DependencyObject InheritanceParent => base.InheritanceParent;

        object EffectiveContent()
        {
            // inside a control's template: the control's content unless set here
            if (!HasLocalValue(ContentProperty) && TemplatedParent is ContentControl cc) return cc.Content;
            return Content;
        }
        DataTemplate EffectiveTemplate()
        {
            if (!HasLocalValue(ContentTemplateProperty) && TemplatedParent is ContentControl cc) return cc.ContentTemplate;
            return ContentTemplate;
        }

        internal override void ApplyTemplateIfAny()
        {
            var content = EffectiveContent();
            UIElement want;
            if (content is UIElement u) want = u;
            else if (EffectiveTemplate() is DataTemplate dt && content != null)
            {
                if (shown is FrameworkElement old && old.Tag == content) return;
                want = dt.LoadContent() as UIElement;
                if (want is FrameworkElement fe) { fe.DataContext = content; fe.Tag ??= content; }
            }
            else if (content != null)
            {
                if (shown is TextBlock tb && tb.Tag == content) return;
                want = new TextBlock { Text = content.ToString(), Tag = content };
            }
            else want = null;
            if (want == shown) return;
            shown?.SetVisualParent(null);
            shown = want;
            if (shown != null)
            {
                if (shown.VisualParent is ContentPresenter other) other.shown = null;
                shown.VisualParent?.InvalidateMeasure();
                shown.VisualParent = null;
                shown.SetVisualParent(this);
            }
        }
        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == ContentProperty || dp == ContentTemplateProperty) InvalidateMeasure();
        }
        internal override IEnumerable<UIElement> VisualChildren => shown != null ? new[] { shown } : Array.Empty<UIElement>();
    }

    public partial class UserControl : Control
    {
        public UserControl() { }
        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == ContentProperty)
            {
                (oldValue as UIElement)?.SetVisualParent(null);
                (newValue as UIElement)?.SetVisualParent(this);
            }
        }
        internal override IEnumerable<UIElement> VisualChildren
            => TemplateRoot != null ? new[] { TemplateRoot } : Content is UIElement u ? new[] { u } : Array.Empty<UIElement>();
    }

    public sealed partial class TextBlock : FrameworkElement
    {
        Documents.InlineCollection inlines;
        Bitmap drawn; string drawnKey;
        public TextBlock() { }
        public Documents.InlineCollection Inlines => inlines ??= new Documents.InlineCollection(this);
        public double BaselineOffset => FontSize;
        protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;

        internal string Shown()
        {
            string t = Text;
            if (string.IsNullOrEmpty(t) && inlines != null && inlines.Count > 0)
                t = string.Concat(inlines.Items.Select(i => i is Documents.LineBreak ? "\n" : (i as Documents.Run)?.Text ?? ""));
            return t ?? "";
        }
        internal void InlinesChanged() { InvalidateMeasure(); }

        protected override Size MeasureOverride(Size availableSize)
        {
            var p = Padding;
            var s = WinePogue.Phone.Text.Measure(Shown(), FontFamily, FontSize, FontWeight, FontStyle, availableSize.Width - p.Left - p.Right, TextWrapping);
            if (LineHeight > 0) s = new Size(s.Width, Math.Max(s.Height, LineHeight));
            return new Size(s.Width + p.Left + p.Right, s.Height + p.Top + p.Bottom);
        }
        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        internal override void Render(DrawingContext dc)
        {
            string t = Shown();
            if (t.Length == 0) return;
            var p = Padding;
            int w = (int)Math.Ceiling(Math.Max(1, renderSize.Width - p.Left - p.Right)), h = (int)Math.Ceiling(Math.Max(1, renderSize.Height - p.Top - p.Bottom));
            var fg = Foreground as SolidColorBrush;
            var color = fg?.Color ?? Colors.White;
            if (fg != null && fg.Opacity < 1) color.A = (byte)(color.A * fg.Opacity);
            string key = t + "|" + w + "|" + h + "|" + FontFamily?.Source + "|" + FontSize + "|" + FontWeight.Value + "|" + FontStyle.Italic + "|" + TextWrapping + "|" + TextAlignment + "|" + color;
            if (key != drawnKey)
            {
                drawn = WinePogue.Phone.Text.Draw(t, FontFamily, FontSize, FontWeight, FontStyle, w, h, TextWrapping, TextAlignment, color);
                drawnKey = key;
            }
            dc.Bitmap(drawn, new Rect(p.Left, p.Top, drawn.Width, drawn.Height));
        }
        internal override bool HitsSelf() => true;
    }

    public sealed partial class Image : FrameworkElement
    {
        public Image() { }
        protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;
        protected override Size MeasureOverride(Size availableSize)
        {
            var b = Source?.Pixels;
            if (b == null) return new Size(0, 0);
            return Fit(b.Width, b.Height, availableSize);
        }
        Size Fit(double w, double h, Size avail)
        {
            var st = Stretch;
            if (st == Stretch.None) return new Size(w, h);
            bool fw = !double.IsInfinity(avail.Width), fh = !double.IsInfinity(avail.Height);
            if (!fw && !fh) return new Size(w, h);
            double sx = fw ? avail.Width / w : double.PositiveInfinity, sy = fh ? avail.Height / h : double.PositiveInfinity;
            switch (st)
            {
                case Stretch.Uniform: { double s = Math.Min(sx, sy); return new Size(w * s, h * s); }
                case Stretch.UniformToFill: { double s = fw && fh ? Math.Max(sx, sy) : Math.Min(sx, sy); return new Size(w * s, h * s); }
                default: return new Size(fw ? avail.Width : w * sy, fh ? avail.Height : h * sx);
            }
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            var b = Source?.Pixels;
            if (b == null) return finalSize;
            return Stretch == Stretch.None ? finalSize : Fit(b.Width, b.Height, finalSize) is var s && Stretch == Stretch.UniformToFill ? finalSize : s;
        }
        internal override void Render(DrawingContext dc)
        {
            var b = Source?.Pixels;
            if (b != null) dc.Picture(b, new Rect(0, 0, renderSize.Width, renderSize.Height), Stretch);
        }
        internal override bool HitsSelf() => Source != null;
        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == SourceProperty && newValue is Media.Imaging.BitmapSource bs)
            {
                if (bs.Bitmap != null) Threading.Dispatcher.Main.BeginInvoke(() => Events.Raise(this, "ImageOpened", this, new RoutedEventArgs { OriginalSource = this }));
            }
        }
    }

    namespace Primitives
    {
        public sealed partial class Popup : FrameworkElement
        {
            internal static readonly List<Popup> Open = new List<Popup>();
            public Popup() { }
            protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;
            internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
            {
                base.OnPropertyChanged(dp, oldValue, newValue);
                if (dp == ChildProperty)
                {
                    if (oldValue is UIElement o) { o.LogicalOwner = null; Layout.Disconnected(o); }
                    if (newValue is UIElement n) n.LogicalOwner = this;
                    Layout.Redraw();
                }
                if (dp == IsOpenProperty)
                {
                    bool open = (bool)newValue;
                    if (open && !Open.Contains(this)) Open.Add(this);
                    if (!open) { Open.Remove(this); if (Child != null) Layout.Disconnected(Child); }
                    Layout.Dirty();
                    Events.Raise(this, open ? "Opened" : "Closed", this, EventArgs.Empty);
                }
            }
            /* where its child is drawn: at the popup (when it is in the tree) moved by the offsets */
            internal Matrix PlacementMatrix()
            {
                var m = Matrix.Translation(HorizontalOffset, VerticalOffset);
                return VisualParent != null ? m.Then(ToRoot()) : m;
            }
            protected override Size MeasureOverride(Size availableSize) => new Size(0, 0);
        }

        public abstract partial class ButtonBase : ContentControl
        {
            bool pressed;
            protected ButtonBase() { }
            public bool IsFocused => Focused.Element == this;
            public bool IsMouseOver => false;
            protected virtual void OnClick()
            {
                Events.Raise(this, "Click", this, new RoutedEventArgs { OriginalSource = this });
                var cmd = Command;
                if (cmd != null && cmd.CanExecute(CommandParameter)) cmd.Execute(CommandParameter);
            }
            protected virtual void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) { }
            void Press(bool p)
            {
                if (pressed == p) return;
                pressed = p;
                SetQuiet(IsPressedProperty, p);
                OnIsPressedChanged(new DependencyPropertyChangedEventArgs(IsPressedProperty, !p, p));
                Layout.Redraw();
            }
            protected override void OnGotFocus(RoutedEventArgs e) { }
            protected override void OnLostFocus(RoutedEventArgs e) { Press(false); }
            protected override void OnKeyDown(Input.KeyEventArgs e)
            {
                if (e.Key == Input.Key.Enter || e.Key == Input.Key.Space) { e.Handled = true; OnClick(); }
            }
            protected override void OnKeyUp(Input.KeyEventArgs e) { }
            protected override void OnMouseEnter(Input.MouseEventArgs e) { }
            protected override void OnMouseLeave(Input.MouseEventArgs e) { }
            protected override void OnMouseLeftButtonDown(Input.MouseButtonEventArgs e)
            {
                if (!IsEnabled) return;
                e.Handled = true;
                CaptureMouse();
                Press(true);
                if (ClickMode == ClickMode.Press) OnClick();
            }
            protected override void OnMouseLeftButtonUp(Input.MouseButtonEventArgs e)
            {
                bool was = pressed;
                ReleaseMouseCapture();
                Press(false);
                if (!was || !IsEnabled) return;
                e.Handled = true;
                var p = e.GetPosition(this);
                if (ClickMode != ClickMode.Press && p.X >= -20 && p.Y >= -20 && p.X <= renderSize.Width + 20 && p.Y <= renderSize.Height + 20) OnClick();
            }
            protected override void OnLostMouseCapture(Input.MouseEventArgs e) { Press(false); }
            protected override void OnMouseMove(Input.MouseEventArgs e) { }
            internal bool Pressed => pressed;
        }

        public abstract partial class RangeBase : Control
        {
            protected RangeBase() { }
            protected virtual void OnMaximumChanged(double oldMaximum, double newMaximum) { }
            protected virtual void OnMinimumChanged(double oldMinimum, double newMinimum) { }
            protected virtual void OnValueChanged(double oldValue, double newValue)
                => Events.Raise(this, "ValueChanged", this, new RoutedPropertyChangedEventArgs<double>(oldValue, newValue));
            internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
            {
                base.OnPropertyChanged(dp, oldValue, newValue);
                if (dp == ValueProperty) OnValueChanged((double)oldValue, (double)newValue);
                else if (dp == MaximumProperty) OnMaximumChanged((double)oldValue, (double)newValue);
                else if (dp == MinimumProperty) OnMinimumChanged((double)oldValue, (double)newValue);
            }
            public override string ToString() => base.ToString() + " Minimum:" + Minimum + " Maximum:" + Maximum + " Value:" + Value;
        }
    }

    public partial class Button : Primitives.ButtonBase
    {
        public Button() { }
        protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;
        public override void OnApplyTemplate() { }
        protected override void OnClick() => base.OnClick();
        /* the phone's button: a white frame around the content, filled while pressed */
        internal override UIElement DefaultLook()
        {
            var inner = (FrameworkElement)base.DefaultLook();
            inner.HorizontalAlignment = HorizontalAlignment.Center;
            inner.VerticalAlignment = VerticalAlignment.Center;
            inner.Margin = new Thickness(10, 3, 10, 5);
            return new Border { BorderThickness = new Thickness(3), BorderBrush = Theme.Foreground, Margin = new Thickness(12), Child = inner, Background = new SolidColorBrush(Colors.Transparent) };
        }
        internal override void Render(DrawingContext dc)
        {
            base.Render(dc);
            if (Template == null && Pressed) dc.Fill(new Rect(12, 12, Math.Max(0, renderSize.Width - 24), Math.Max(0, renderSize.Height - 24)), Theme.Accent);
        }
    }

    public partial class ProgressBar : Primitives.RangeBase
    {
        public ProgressBar() { }
        protected override void OnValueChanged(double oldValue, double newValue) { base.OnValueChanged(oldValue, newValue); Layout.Redraw(); }
        public override void OnApplyTemplate() { }
        protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;
        protected override Size MeasureOverride(Size availableSize) => TemplateRoot != null ? base.MeasureOverride(availableSize) : new Size(0, 6);
        internal override void Render(DrawingContext dc)
        {
            if (TemplateRoot != null) return;
            double w = renderSize.Width, h = renderSize.Height;
            var accent = Foreground is SolidColorBrush sb && sb != Theme.Foreground ? (Brush)sb : Theme.Accent;
            if (IsIndeterminate)
            {
                // the phone's moving dots
                double t = (Environment.TickCount64 % 2400) / 2400.0;
                for (int i = 0; i < 5; i++)
                {
                    double x = ((t + i * 0.05) % 1.0);
                    x = x < 0.5 ? x * 1.4 : 0.7 + (x - 0.5) * 0.6;
                    dc.Fill(new Rect(x * w, (h - 4) / 2, 4, 4), accent);
                }
                Layout.Redraw();
                return;
            }
            double range = Maximum - Minimum, f = range > 0 ? Math.Clamp((Value - Minimum) / range, 0, 1) : 0;
            dc.Fill(new Rect(0, (h - 4) / 2, w, 4), new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)));
            dc.Fill(new Rect(0, (h - 4) / 2, w * f, 4), accent);
        }
    }

    public partial class TextBox : Control
    {
        public TextBox() { }
        public double BaselineOffset => FontSize;
        protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;
        public void Select(int start, int length) { SelectionStart = start; SelectionLength = length; }
        public void SelectAll() { SelectionStart = 0; SelectionLength = Text?.Length ?? 0; }
        public string SelectedText { get => Text?.Substring(Math.Min(SelectionStart, Text.Length), Math.Min(SelectionLength, Text.Length - Math.Min(SelectionStart, Text.Length))) ?? ""; set { } }
        public int SelectionStart { get; set; }
        public int SelectionLength { get; set; }
        public Rect GetRectFromCharacterIndex(int charIndex) => GetRectFromCharacterIndex(charIndex, false);
        public Rect GetRectFromCharacterIndex(int charIndex, bool trailingEdge)
        {
            string t = (Text ?? "").Substring(0, Math.Clamp(charIndex + (trailingEdge ? 1 : 0), 0, Text?.Length ?? 0));
            var s = WinePogue.Phone.Text.Measure(t, FontFamily, FontSize, FontWeight, FontStyle, double.PositiveInfinity, TextWrapping.NoWrap);
            return new Rect(s.Width + 8, 4, 1, s.Height);
        }
        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == TextProperty)
            {
                SelectionStart = Math.Min(SelectionStart, ((string)newValue)?.Length ?? 0);
                Threading.Dispatcher.Main.BeginInvoke(() => Events.Raise(this, "TextChanged", this, new TextChangedEventArgs { OriginalSource = this }));
            }
        }
        protected override Size MeasureOverride(Size availableSize)
        {
            if (TemplateRoot != null) return base.MeasureOverride(availableSize);
            var s = WinePogue.Phone.Text.Measure(string.IsNullOrEmpty(Text) ? "Wg" : Text, FontFamily, FontSize, FontWeight, FontStyle, availableSize.Width - 36, TextWrapping);
            return new Size(Math.Min(availableSize.Width, s.Width + 36), s.Height + 30);
        }
        internal override void Render(DrawingContext dc)
        {
            if (TemplateRoot != null) return;
            var r = new Rect(12, 12, Math.Max(0, renderSize.Width - 24), Math.Max(0, renderSize.Height - 24));
            bool focus = Focused.Element == this;
            dc.Fill(r, focus ? new SolidColorBrush(Colors.White) : new SolidColorBrush(Color.FromArgb(0xBF, 0xFF, 0xFF, 0xFF)));
            string t = Text ?? "";
            if (focus && (Environment.TickCount64 / 500) % 2 == 0) t += "|";
            if (focus) Layout.Redraw();
            int w = (int)Math.Max(1, r.Width - 12), h = (int)Math.Max(1, r.Height - 6);
            var bmp = WinePogue.Phone.Text.Draw(t, FontFamily, FontSize, FontWeight, FontStyle, w, h, TextWrapping, TextAlignment, Colors.Black);
            dc.Bitmap(bmp, new Rect(r.X + 6, r.Y + 3, bmp.Width, bmp.Height));
        }
        internal override bool HitsSelf() => true;
        protected override void OnMouseMove(Input.MouseEventArgs e) { }
        protected override void OnMouseEnter(Input.MouseEventArgs e) { }
        protected override void OnMouseLeave(Input.MouseEventArgs e) { }
        protected override void OnMouseLeftButtonDown(Input.MouseButtonEventArgs e) { e.Handled = true; Focus(); }
        protected override void OnMouseLeftButtonUp(Input.MouseButtonEventArgs e) { e.Handled = true; SoftKeyboard.Show(this); }
        protected override void OnKeyUp(Input.KeyEventArgs e) { }
        protected override void OnKeyDown(Input.KeyEventArgs e)
        {
            if (IsReadOnly) return;
            string t = Text ?? "";
            if (e.Key == Input.Key.Back) { if (t.Length > 0) Text = t.Substring(0, t.Length - 1); e.Handled = true; }
            else if (e.Key == Input.Key.Enter && AcceptsReturn) { Text = t + "\n"; e.Handled = true; }
        }
        protected override void OnGotFocus(RoutedEventArgs e) { Layout.Redraw(); }
        protected override void OnLostFocus(RoutedEventArgs e) { Layout.Redraw(); }
        protected override void OnTextInputStart(Input.TextCompositionEventArgs e) { }
        protected override void OnTextInputUpdate(Input.TextCompositionEventArgs e) { }
        protected override void OnTextInput(Input.TextCompositionEventArgs e)
        {
            if (IsReadOnly || string.IsNullOrEmpty(e.Text) || e.Text[0] < ' ') return;
            string t = Text ?? "";
            if (MaxLength > 0 && t.Length >= MaxLength) return;
            Text = t + e.Text;
            e.Handled = true;
        }
        protected override void OnLostMouseCapture(Input.MouseEventArgs e) { }
    }

    public sealed partial class PasswordBox : Control
    {
        public PasswordBox() { }
        public double BaselineOffset => FontSize;
        public void SelectAll() { }
        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == PasswordProperty) Threading.Dispatcher.Main.BeginInvoke(() => Events.Raise(this, "PasswordChanged", this, new RoutedEventArgs { OriginalSource = this }));
        }
        protected override Size MeasureOverride(Size availableSize)
            => new Size(Math.Min(availableSize.Width, 200), WinePogue.Phone.Text.Measure("Wg", FontFamily, FontSize, FontWeight, FontStyle, double.PositiveInfinity, TextWrapping.NoWrap).Height + 30);
        internal override void Render(DrawingContext dc)
        {
            var r = new Rect(12, 12, Math.Max(0, renderSize.Width - 24), Math.Max(0, renderSize.Height - 24));
            dc.Fill(r, new SolidColorBrush(Focused.Element == this ? Colors.White : Color.FromArgb(0xBF, 0xFF, 0xFF, 0xFF)));
            var bmp = WinePogue.Phone.Text.Draw(new string('●', Password?.Length ?? 0), FontFamily, FontSize, FontWeight, FontStyle, (int)Math.Max(1, r.Width - 12), (int)Math.Max(1, r.Height - 6), TextWrapping.NoWrap, TextAlignment.Left, Colors.Black);
            dc.Bitmap(bmp, new Rect(r.X + 6, r.Y + 3, bmp.Width, bmp.Height));
        }
        internal override bool HitsSelf() => true;
        protected override void OnMouseMove(Input.MouseEventArgs e) { }
        protected override void OnMouseEnter(Input.MouseEventArgs e) { }
        protected override void OnMouseLeave(Input.MouseEventArgs e) { }
        protected override void OnMouseLeftButtonDown(Input.MouseButtonEventArgs e) { e.Handled = true; Focus(); }
        protected override void OnMouseLeftButtonUp(Input.MouseButtonEventArgs e) { e.Handled = true; SoftKeyboard.Show(this); }
        protected override void OnKeyUp(Input.KeyEventArgs e) { }
        protected override void OnKeyDown(Input.KeyEventArgs e)
        {
            string t = Password ?? "";
            if (e.Key == Input.Key.Back && t.Length > 0) { Password = t.Substring(0, t.Length - 1); e.Handled = true; }
        }
        protected override void OnGotFocus(RoutedEventArgs e) { }
        protected override void OnLostFocus(RoutedEventArgs e) { }
        protected override void OnTextInputStart(Input.TextCompositionEventArgs e) { }
        protected override void OnTextInputUpdate(Input.TextCompositionEventArgs e) { }
        protected override void OnTextInput(Input.TextCompositionEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Text) || e.Text[0] < ' ') return;
            Password = (Password ?? "") + e.Text;
            e.Handled = true;
        }
        protected override void OnLostMouseCapture(Input.MouseEventArgs e) { }
    }

    public partial class TextChangedEventArgs : RoutedEventArgs { public TextChangedEventArgs() { } }

}

namespace System.Windows
{
    public abstract partial class FrameworkTemplate : DependencyObject
    {
        /* the XAML of the template, made into elements each time it is used */
        internal Func<FrameworkElement, DependencyObject> Factory;
        protected FrameworkTemplate() { }
        internal DependencyObject Build(FrameworkElement templatedParent)
        {
            if (Factory == null) return null;
            try { return Factory(templatedParent); }
            catch (Exception e) { Log.Write("template: " + e); return null; }
        }
    }
    public partial class DataTemplate : FrameworkTemplate
    {
        public DataTemplate() { }
        public DependencyObject LoadContent() => Build(null);
    }
}

namespace System.Windows.Controls
{
    public sealed partial class ControlTemplate : FrameworkTemplate { public ControlTemplate() { } }
    public sealed partial class ItemsPanelTemplate : FrameworkTemplate { public ItemsPanelTemplate() { } }
}

namespace System.Windows.Shapes
{
    public abstract partial class Shape : FrameworkElement
    {
        protected Shape() { }
        public virtual Media.Transform GeometryTransform => new Media.MatrixTransform();
        protected override Size MeasureOverride(Size availableSize) => new Size(0, 0);
        protected override Size ArrangeOverride(Size finalSize) => finalSize;
        internal override bool HitsSelf() => Fill != null;
    }
    public sealed partial class Rectangle : Shape
    {
        public Rectangle() { }
        internal override void Render(DrawingContext dc)
        {
            var r = new Rect(0, 0, renderSize.Width, renderSize.Height);
            double t = Stroke != null ? StrokeThickness : 0;
            dc.Fill(new Rect(t, t, Math.Max(0, r.Width - 2 * t), Math.Max(0, r.Height - 2 * t)), Fill);
            if (t > 0) dc.Frame(r, new Thickness(t), Stroke);
        }
    }
    public sealed partial class Ellipse : Shape
    {
        Bitmap drawn; string key;
        public Ellipse() { }
        internal override void Render(DrawingContext dc)
        {
            int w = (int)Math.Ceiling(renderSize.Width), h = (int)Math.Ceiling(renderSize.Height);
            if (w <= 0 || h <= 0) return;
            uint fill = Fill?.Solid(1) ?? 0, stroke = Stroke?.Solid(1) ?? 0;
            double t = Stroke != null ? StrokeThickness : 0;
            string k = w + "|" + h + "|" + fill + "|" + stroke + "|" + t;
            if (k != key)
            {
                key = k;
                drawn = new Bitmap(w, h);
                double cx = w / 2.0, cy = h / 2.0;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double dx = (x + 0.5 - cx) / cx, dy = (y + 0.5 - cy) / cy, d = Math.Sqrt(dx * dx + dy * dy);
                        double edge = 1.0 / Math.Max(1, Math.Min(cx, cy));
                        double inside = Math.Clamp((1 - d) / edge + 0.5, 0, 1);
                        if (inside <= 0) continue;
                        double ring = t > 0 ? Math.Clamp((d - (1 - t / Math.Min(cx, cy))) / edge + 0.5, 0, 1) : 0;
                        uint c = ring > 0.5 ? stroke : fill;
                        uint a = (uint)((c >> 24) * inside);
                        double f = (c >> 24) > 0 ? (double)a / (c >> 24) : 0;
                        drawn.Pixels[y * w + x] = (int)((a << 24) | ((uint)(((c >> 16) & 255) * f) << 16) | ((uint)(((c >> 8) & 255) * f) << 8) | (uint)((c & 255) * f));
                    }
            }
            dc.Bitmap(drawn, new Rect(0, 0, w, h));
        }
    }
}

namespace System.Windows.Documents
{
    public sealed partial class InlineCollection : TextElementCollection<Inline>
    {
        readonly Controls.TextBlock owner;
        internal InlineCollection() { }
        internal InlineCollection(Controls.TextBlock owner) { this.owner = owner; }
        public void Add(string text) => Add(new Run { Text = text });
        internal override void Changed() => owner?.InlinesChanged();
    }
    public sealed partial class Run : Inline
    {
        public Run() { }
        public string Text { get; set; }
    }
    public sealed partial class LineBreak : Inline { public LineBreak() { } }
    public abstract partial class Inline : TextElement { protected Inline() { } }
}

namespace WinePogue.Phone
{
    /* the element with the keyboard's focus */
    internal static class Focused
    {
        public static System.Windows.Controls.Control Element;
        public static void Set(System.Windows.Controls.Control c)
        {
            if (Element == c) return;
            var old = Element;
            Element = c;
            if (old != null) Input.Raise(old, "LostFocus", new System.Windows.RoutedEventArgs { OriginalSource = old });
            if (c != null) Input.Raise(c, "GotFocus", new System.Windows.RoutedEventArgs { OriginalSource = c });
        }
    }

    /* the phone's on-screen keyboard: the computer's keyboard types into the focused text box */
    internal static class SoftKeyboard
    {
        public static void Show(System.Windows.Controls.Control c) => Focused.Set(c);
    }
}
