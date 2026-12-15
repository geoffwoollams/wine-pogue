// Data binding: a property takes its value from a path on the element's data context (or a named element, or a
// source), read again each time the value is asked for, so it follows the source without change notifications.
using System;
using System.Globalization;
using System.Reflection;
using System.Windows;

namespace System.Windows.Data
{
    public abstract partial class BindingBase
    {
        protected BindingBase() { }
        public object FallbackValue { get; set; }
        public string StringFormat { get; set; }
        public object TargetNullValue { get; set; }
        protected internal void CheckSealed() { }
    }

    public partial class Binding : BindingBase, System.ComponentModel.ISupportInitialize
    {
        public Binding() { }
        public Binding(string path) { Path = new PropertyPath(path); }
        public PropertyPath Path { get; set; }
        public BindingMode Mode { get; set; }
        public object Source { get; set; }
        public IValueConverter Converter { get; set; }
        public CultureInfo ConverterCulture { get; set; }
        public object ConverterParameter { get; set; }
        public bool NotifyOnValidationError { get; set; }
        public bool ValidatesOnDataErrors { get; set; }
        public bool ValidatesOnExceptions { get; set; }
        public bool ValidatesOnNotifyDataErrors { get; set; }
        public string ElementName { get; set; }
        public RelativeSource RelativeSource { get; set; }
        public UpdateSourceTrigger UpdateSourceTrigger { get; set; }
        public bool BindsDirectlyToSource { get; set; }
        void System.ComponentModel.ISupportInitialize.BeginInit() { }
        void System.ComponentModel.ISupportInitialize.EndInit() { }
    }

    public partial class RelativeSource
    {
        public RelativeSource() { }
        public RelativeSource(RelativeSourceMode mode) { Mode = mode; }
        public RelativeSourceMode Mode { get; set; }
    }

    public sealed partial class BindingExpression : BindingExpressionBase
    {
        readonly Binding binding;
        readonly DependencyProperty target;
        DependencyObject owner;
        object item;

        internal BindingExpression(Binding binding, DependencyProperty target) { this.binding = binding; this.target = target; }

        public object DataItem => item;
        public Binding ParentBinding => binding;
        public void UpdateSource() { }

        internal object Evaluate(DependencyObject on)
        {
            owner = on;
            object v;
            try
            {
                object src = Source(on);
                item = src;
                v = Walk(src, binding.Path?.Path);
            }
            catch (Exception e) { WinePogue.Phone.Log.Write("binding " + binding.Path?.Path + ": " + e.Message); v = DependencyProperty.UnsetValue; }
            if (v == DependencyProperty.UnsetValue) return binding.FallbackValue ?? target.Metadata.DefaultValue;
            if (v == null && binding.TargetNullValue != null) v = binding.TargetNullValue;
            if (binding.Converter != null)
                v = binding.Converter.Convert(v, target.PropertyType, binding.ConverterParameter, binding.ConverterCulture ?? CultureInfo.CurrentCulture);
            if (binding.StringFormat != null && v != null)
            {
                string f = binding.StringFormat;
                v = f.Contains("{") ? string.Format(CultureInfo.CurrentCulture, f, v) : string.Format(CultureInfo.CurrentCulture, "{0:" + f + "}", v);
            }
            if (v != null && !target.PropertyType.IsInstanceOfType(v))
            {
                if (target.PropertyType == typeof(string)) v = v.ToString();
                else v = DependencyObject.Coerce(target, v is string ? v : v.ToString());
            }
            return v;
        }

        object Source(DependencyObject on)
        {
            if (binding.Source != null) return binding.Source;
            if (binding.ElementName != null)
                return (on as FrameworkElement)?.FindName(binding.ElementName) ?? DependencyProperty.UnsetValue;
            if (binding.RelativeSource?.Mode == RelativeSourceMode.Self) return on;
            if (binding.RelativeSource?.Mode == RelativeSourceMode.TemplatedParent) return (on as FrameworkElement)?.TemplatedParent ?? DependencyProperty.UnsetValue;
            // the data context: the element's own (unless this binding is the data context), else inherited
            if (target == FrameworkElement.DataContextProperty)
            {
                for (var p = on.InheritanceParent; p != null; p = p.InheritanceParent)
                    if (p.TryGetInherited("DataContext", out var d)) return d;
                return null;
            }
            return on.GetValue(FrameworkElement.DataContextProperty);
        }

        internal static object Walk(object src, string path)
        {
            if (string.IsNullOrEmpty(path) || path == ".") return src;
            foreach (var raw in path.Split('.'))
            {
                if (src == null || src == DependencyProperty.UnsetValue) return DependencyProperty.UnsetValue;
                string part = raw.Trim();
                string index = null;
                int br = part.IndexOf('[');
                if (br >= 0) { index = part.Substring(br + 1).TrimEnd(']'); part = part.Substring(0, br); }
                if (part.StartsWith("(")) part = part.Trim('(', ')').Split('.')[^1];
                if (part.Length > 0)
                {
                    var t = src.GetType();
                    var p = t.GetProperty(part, BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
                    if (p != null && p.GetIndexParameters().Length == 0) src = p.GetValue(src);
                    else
                    {
                        var f = t.GetField(part, BindingFlags.Public | BindingFlags.Instance);
                        if (f != null) src = f.GetValue(src);
                        else return DependencyProperty.UnsetValue;
                    }
                }
                if (index != null && src != null)
                {
                    if (src is System.Collections.IList l && int.TryParse(index, out int i)) src = i >= 0 && i < l.Count ? l[i] : DependencyProperty.UnsetValue;
                    else
                    {
                        var ip = src.GetType().GetProperty("Item");
                        if (ip == null) return DependencyProperty.UnsetValue;
                        var pt = ip.GetIndexParameters();
                        src = ip.GetValue(src, new[] { pt.Length == 1 && pt[0].ParameterType == typeof(int) ? (object)int.Parse(index) : index });
                    }
                }
            }
            return src;
        }
    }
}

namespace System.Windows
{
    public sealed partial class PropertyPath
    {
        readonly string path;
        public PropertyPath(string path, params object[] pathParameters) { this.path = path; }
        public PropertyPath(object parameter) { path = parameter is DependencyProperty dp ? dp.Name : parameter?.ToString(); }
        public string Path => path;
    }
}
