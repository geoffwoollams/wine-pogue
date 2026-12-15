// Silverlight's property system: dependency properties keep a value per object (set locally, by a style, by a binding,
// inherited from the parent element, or the property's default), and say when it changes.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Data;

namespace WinePogue.Phone
{
    /* used by the generated stubs: every dependency property is a real one, with the default Silverlight gives it */
    public static class Properties
    {
        // properties whose value children take from their parent when they have none of their own
        static readonly HashSet<string> inherited = new HashSet<string>
        { "DataContext", "FontSize", "FontFamily", "Foreground", "FontWeight", "FontStyle", "FontStretch", "Language", "FlowDirection", "CharacterSpacing" };
        static readonly Dictionary<string, object> defaults = new Dictionary<string, object>
        {
            ["Opacity"] = 1.0, ["IsHitTestVisible"] = true, ["Width"] = double.NaN, ["Height"] = double.NaN,
            ["MaxWidth"] = double.PositiveInfinity, ["MaxHeight"] = double.PositiveInfinity,
            ["HorizontalAlignment"] = HorizontalAlignment.Stretch, ["VerticalAlignment"] = VerticalAlignment.Stretch,
            ["IsEnabled"] = true, ["IsTabStop"] = true, ["FontSize"] = 20.0, ["UseLayoutRounding"] = true,
            ["ScaleX"] = 1.0, ["ScaleY"] = 1.0, ["RowSpan"] = 1, ["ColumnSpan"] = 1, ["Volume"] = 0.5, ["AutoPlay"] = true,
            ["StrokeThickness"] = 1.0, ["StrokeMiterLimit"] = 10.0, ["Maximum"] = 1.0, ["SmallChange"] = 0.1, ["LargeChange"] = 1.0,
            ["SpeedRatio"] = 1.0, ["AccelerationRatio"] = 0.0, ["IsDropDownOpen"] = false, ["SelectedIndex"] = -1,
            ["MaxLength"] = 0, ["CaretBrush"] = null, ["IsReadOnly"] = false, ["AllowDrop"] = false, ["Stretch"] = System.Windows.Media.Stretch.Uniform,
            ["BufferingTime"] = TimeSpan.FromSeconds(5), ["Balance"] = 0.0, ["IsMuted"] = false, ["MaxLines"] = 0,
        };

        public static DependencyProperty Register(Type owner, string name, Type type, bool attached)
        {
            object def;
            if (!defaults.TryGetValue(name, out def) || (def != null && !type.IsInstanceOfType(def)))
                def = type.IsValueType ? Activator.CreateInstance(type) : null;
            if (name == "Stretch" && owner.Name == "Viewbox") def = System.Windows.Media.Stretch.Uniform;
            if ((name == "Width" || name == "Height") && type == typeof(GridLength)) def = new GridLength(1, GridUnitType.Star);
            if (name == "Maximum" && (owner.Name == "ProgressBar" || owner.Name == "Slider")) def = owner.Name == "Slider" ? 10.0 : 100.0;
            if (name == "Foreground" && type == typeof(System.Windows.Media.Brush)) def = Theme.Foreground;
            if (name == "FontFamily" && type == typeof(System.Windows.Media.FontFamily)) def = Theme.FontFamily;
            if (name == "FontWeight" && type == typeof(FontWeight)) def = FontWeights.Normal;
            if (name == "FontStretch" && type == typeof(FontStretch)) def = FontStretches.Normal;
            if (name == "Orientation" && owner.Name == "StackPanel") def = System.Windows.Controls.Orientation.Vertical;
            var dp = new DependencyProperty(name, type, owner, new PropertyMetadata(def), attached);
            dp.Inherits = inherited.Contains(name);
            return dp;
        }

        /* a stored value as the property's type (numbers stored as another type are turned) */
        public static T As<T>(object v)
        {
            if (v is T t) return t;
            if (v == null || v == DependencyProperty.UnsetValue) return default;
            try { return (T)Convert.ChangeType(v, typeof(T), System.Globalization.CultureInfo.InvariantCulture); }
            catch { return default; }
        }
    }

    /* the phone's dark theme: the default brushes and fonts of its built-in resources */
    public static partial class Theme
    {
        public static readonly System.Windows.Media.FontFamily FontFamily = new System.Windows.Media.FontFamily("Segoe WP");
        public static System.Windows.Media.SolidColorBrush Foreground => brush ??= new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.White);
        static System.Windows.Media.SolidColorBrush brush;
    }
}

namespace System.Windows
{
    public partial class DependencyProperty
    {
        public static readonly object UnsetValue = new object();
        static int count;
        internal readonly string Name;
        internal readonly Type PropertyType, OwnerType;
        internal readonly PropertyMetadata Metadata;
        internal readonly bool Attached;
        internal readonly int Id;
        internal bool Inherits;
        // properties that change the size or the place of an element
        internal bool AffectsMeasure;

        internal DependencyProperty(string name, Type type, Type owner, PropertyMetadata metadata, bool attached)
        {
            Name = name; PropertyType = type; OwnerType = owner; Metadata = metadata ?? new PropertyMetadata(null); Attached = attached;
            Id = System.Threading.Interlocked.Increment(ref count);
            if (Metadata.DefaultValue == null && type.IsValueType) Metadata.DefaultValue = Activator.CreateInstance(type);
            AffectsMeasure = name switch
            {
                "Width" or "Height" or "MinWidth" or "MinHeight" or "MaxWidth" or "MaxHeight" or "Margin" or "Padding" or "Visibility"
                    or "HorizontalAlignment" or "VerticalAlignment" or "Text" or "FontSize" or "FontFamily" or "FontWeight" or "Source"
                    or "Content" or "Child" or "Orientation" or "Row" or "Column" or "RowSpan" or "ColumnSpan" or "Left" or "Top"
                    or "BorderThickness" or "Stretch" or "TextWrapping" or "ContentTemplate" or "Template" or "Style" => true,
                _ => false,
            };
        }

        public static DependencyProperty Register(string name, Type propertyType, Type ownerType, PropertyMetadata typeMetadata)
            => new DependencyProperty(name, propertyType, ownerType, typeMetadata, false) { AffectsMeasure = true };
        public static DependencyProperty RegisterAttached(string name, Type propertyType, Type ownerType, PropertyMetadata defaultMetadata)
            => new DependencyProperty(name, propertyType, ownerType, defaultMetadata, true) { AffectsMeasure = true };
        public PropertyMetadata GetMetadata(Type forType) => Metadata;
        public override string ToString() => OwnerType.Name + "." + Name;
    }

    public partial class PropertyMetadata
    {
        object def;
        internal PropertyChangedCallback Callback;
        public PropertyMetadata(PropertyChangedCallback propertyChangedCallback) { Callback = propertyChangedCallback; }
        public PropertyMetadata(object defaultValue) { def = defaultValue; }
        public PropertyMetadata(object defaultValue, PropertyChangedCallback propertyChangedCallback) { def = defaultValue; Callback = propertyChangedCallback; }
        public object DefaultValue { get => def; internal set => def = value; }
    }

    public partial struct DependencyPropertyChangedEventArgs
    {
        readonly DependencyProperty property; readonly object oldValue, newValue;
        internal DependencyPropertyChangedEventArgs(DependencyProperty p, object o, object n) { property = p; oldValue = o; newValue = n; }
        public DependencyProperty Property => property;
        public object OldValue => oldValue;
        public object NewValue => newValue;
    }

    public abstract partial class DependencyObject
    {
        Dictionary<DependencyProperty, object> values;
        Dictionary<DependencyProperty, BindingExpression> bindings;

        protected DependencyObject() { }

        public System.Windows.Threading.Dispatcher Dispatcher => System.Windows.Threading.Dispatcher.Main;
        public bool CheckAccess() => Dispatcher.CheckAccess();

        /* the element whose inherited values (font, foreground, data context) this one takes */
        internal virtual DependencyObject InheritanceParent => null;
        /* a value from a style, a template's binding... (none by default) */
        internal virtual bool TryGetStyleValue(DependencyProperty dp, out object v) { v = null; return false; }

        public object GetValue(DependencyProperty dp)
        {
            if (dp == null) throw new ArgumentNullException(nameof(dp));
            if (bindings != null && bindings.TryGetValue(dp, out var b)) return b.Evaluate(this);
            if (values != null && values.TryGetValue(dp, out var v)) return v;
            if (TryGetStyleValue(dp, out v)) return v;
            if (dp.Inherits)
                for (var p = InheritanceParent; p != null; p = p.InheritanceParent)
                    if (p.TryGetInherited(dp.Name, out v)) return v;
            return dp.Metadata.DefaultValue;
        }

        /* this element's own value (or its style's) of an inherited property of that name, whichever class declares it */
        internal bool TryGetInherited(string name, out object v)
        {
            if (values != null)
                foreach (var kv in values)
                    if (kv.Key.Name == name && kv.Key.Inherits) { v = kv.Value; return true; }
            if (bindings != null)
                foreach (var kv in bindings)
                    if (kv.Key.Name == name && kv.Key.Inherits && name != "DataContext") { v = kv.Value.Evaluate(this); return true; }
            if (bindings != null && name == "DataContext")
                foreach (var kv in bindings)
                    if (kv.Key.Name == name) { v = kv.Value.Evaluate(InheritanceParent ?? this); return true; }
            v = null;
            return false;
        }

        public void SetValue(DependencyProperty dp, object value)
        {
            if (dp == null) throw new ArgumentNullException(nameof(dp));
            if (value is Binding binding) { SetBinding(dp, binding); return; }
            object old = GetValue(dp);
            value = Coerce(dp, value);
            bindings?.Remove(dp);
            (values ??= new Dictionary<DependencyProperty, object>())[dp] = value;
            if (!Equals(old, value)) Changed(dp, old, value);
        }

        internal static object Coerce(DependencyProperty dp, object value)
        {
            if (value == null || dp.PropertyType == typeof(object) || dp.PropertyType.IsInstanceOfType(value)) return value;
            if (value is IConvertible && (dp.PropertyType.IsPrimitive || dp.PropertyType.IsEnum))
            {
                try
                {
                    if (dp.PropertyType.IsEnum) return Enum.ToObject(dp.PropertyType, value);
                    return Convert.ChangeType(value, dp.PropertyType, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch { }
            }
            if (value is string s) try { return WinePogue.Phone.Xaml.Convert(s, dp.PropertyType, null); } catch { }
            return value;
        }

        /* set by the runtime itself (ActualWidth ...): no change callbacks to the app */
        internal void SetQuiet(DependencyProperty dp, object value) => (values ??= new Dictionary<DependencyProperty, object>())[dp] = value;

        internal BindingExpression SetBinding(DependencyProperty dp, Binding binding)
        {
            var e = new BindingExpression(binding, dp);
            object old = GetValue(dp);
            values?.Remove(dp);
            (bindings ??= new Dictionary<DependencyProperty, BindingExpression>())[dp] = e;
            object now = GetValue(dp);
            if (!Equals(old, now)) Changed(dp, old, now);
            return e;
        }
        internal BindingExpression GetBinding(DependencyProperty dp) => bindings != null && bindings.TryGetValue(dp, out var b) ? b : null;
        internal bool HasLocalValue(DependencyProperty dp) => (values != null && values.ContainsKey(dp)) || (bindings != null && bindings.ContainsKey(dp));

        public void ClearValue(DependencyProperty dp)
        {
            if (!HasLocalValue(dp)) return;
            object old = GetValue(dp);
            values?.Remove(dp);
            bindings?.Remove(dp);
            object now = GetValue(dp);
            if (!Equals(old, now)) Changed(dp, old, now);
        }

        public object ReadLocalValue(DependencyProperty dp)
        {
            if (bindings != null && bindings.TryGetValue(dp, out var b)) return b;
            return values != null && values.TryGetValue(dp, out var v) ? v : DependencyProperty.UnsetValue;
        }
        public object GetAnimationBaseValue(DependencyProperty dp) => GetValue(dp);

        void Changed(DependencyProperty dp, object old, object now)
        {
            OnPropertyChanged(dp, old, now);
            var cb = dp.Metadata.Callback;
            if (cb != null)
            {
                try { cb(this, new DependencyPropertyChangedEventArgs(dp, old, now)); }
                catch (Exception e) { WinePogue.Phone.Log.Write("property " + dp + " changed: " + e); throw; }
            }
        }
        /* for the runtime's own classes: layout, the visual tree */
        internal virtual void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue) { }
    }
}
