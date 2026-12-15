// XAML: the app's pages, controls and App.xaml, read from its assemblies' resources (Application.LoadComponent) or
// given as text (XamlReader.Load), made into objects: elements, properties (attributes, property elements, attached
// properties), events wired to the component's methods, x:Name, resources with {StaticResource}, {Binding},
// {TemplateBinding}, styles and templates.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Linq;

namespace WinePogue.Phone
{
    public static class Xaml
    {
        const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
        const string MC = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        static readonly string[] presentation = { "http://schemas.microsoft.com/winfx/2006/xaml/presentation", "http://schemas.microsoft.com/client/2007" };
        static readonly string[] namespaces =
        {
            "System.Windows", "System.Windows.Controls", "System.Windows.Controls.Primitives", "System.Windows.Media", "System.Windows.Media.Imaging",
            "System.Windows.Media.Animation", "System.Windows.Shapes", "System.Windows.Documents", "System.Windows.Input", "System.Windows.Data",
            "System.Windows.Media.Effects", "System.Windows.Navigation", "System.Windows.Automation", "System.Windows.Media.Media3D",
        };
        static readonly Dictionary<string, Type> builtIn = new Dictionary<string, Type>();

        /* what loading one document needs: its root (event handlers), assembly, names, and the objects being built */
        sealed class Context
        {
            public object Root;
            public Assembly Assembly;
            public NameScope Names = new NameScope();
            public FrameworkElement TemplatedParent;
            public readonly List<object> Stack = new List<object>();
            public HashSet<string> Ignorable = new HashSet<string>();
        }

        public static void LoadInto(object component, string xaml, Assembly asm)
        {
            var doc = XDocument.Parse(xaml);
            var ctx = new Context { Root = component, Assembly = asm ?? component.GetType().Assembly };
            Build(doc.Root, ctx, component);
            if (component is FrameworkElement fe) fe.Names = ctx.Names;
        }

        public static object Load(string xaml, Assembly asm = null)
        {
            var doc = XDocument.Parse(xaml);
            var ctx = new Context { Assembly = asm ?? Resources.EntryAssembly };
            var o = Build(doc.Root, ctx, null);
            if (o is FrameworkElement fe) fe.Names = ctx.Names;
            return o;
        }

        static void Ignorables(XElement e, Context ctx)
        {
            var ig = e.Attribute(XName.Get("Ignorable", MC));
            if (ig != null)
                foreach (var p in ig.Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var ns = e.GetNamespaceOfPrefix(p);
                    if (ns != null) ctx.Ignorable.Add(ns.NamespaceName);
                }
        }
        static bool Ignored(XName n, Context ctx) => n.NamespaceName == MC || ctx.Ignorable.Contains(n.NamespaceName);

        /* the type an element names */
        static Type TypeOf(XName name, Context ctx)
        {
            string ns = name.NamespaceName, local = name.LocalName;
            if (presentation.Contains(ns) || ns.Length == 0) return BuiltIn(local);
            if (ns == X)
                return local switch
                {
                    "String" => typeof(string), "Double" => typeof(double), "Int32" => typeof(int), "Boolean" => typeof(bool), "Object" => typeof(object),
                    "Char" => typeof(char), "Byte" => typeof(byte), "Int64" => typeof(long), "Single" => typeof(float), "TimeSpan" => typeof(TimeSpan), _ => null,
                };
            if (ns.StartsWith("clr-namespace:"))
            {
                string rest = ns.Substring(14), clrNs = rest, asmName = null;
                int semi = rest.IndexOf(';');
                if (semi >= 0)
                {
                    clrNs = rest.Substring(0, semi);
                    int a = rest.IndexOf("assembly=", semi);
                    if (a >= 0) asmName = rest.Substring(a + 9).Trim();
                }
                string full = clrNs + "." + local;
                Assembly asm = ctx.Assembly;
                if (!string.IsNullOrEmpty(asmName))
                {
                    if (asmName == "mscorlib" || asmName == "System" || asmName.StartsWith("System.Core"))
                        return Type.GetType(full) ?? typeof(object).Assembly.GetType(full) ?? typeof(Uri).Assembly.GetType(full);
                    asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => string.Equals(x.GetName().Name, asmName, StringComparison.OrdinalIgnoreCase));
                    if (asm == null) try { asm = Assembly.Load(new AssemblyName(asmName)); } catch (Exception e) { Log.Write("XAML: assembly " + asmName + ": " + e.Message); }
                }
                var t = asm?.GetType(full);
                if (t == null)
                    foreach (var other in AppDomain.CurrentDomain.GetAssemblies())
                        if ((t = other.GetType(full)) != null) break;
                return t;
            }
            return BuiltIn(local);
        }

        static Type BuiltIn(string local)
        {
            lock (builtIn)
            {
                if (builtIn.TryGetValue(local, out var t)) return t;
                foreach (var asm in new[] { typeof(UIElement).Assembly }.Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "Microsoft.Phone")))
                    foreach (var ns in namespaces)
                        if ((t = asm.GetType(ns + "." + local)) != null && t.IsPublic) { builtIn[local] = t; return t; }
                builtIn[local] = null;
                return null;
            }
        }

        /* the object for element e (or the component itself for the document's root) */
        static object Build(XElement e, Context ctx, object instance)
        {
            if (Log.Tracing) Log.Trace("XAML " + e.Name.LocalName);
            Ignorables(e, ctx);
            object o = instance;
            Type type = instance?.GetType();
            if (o == null)
            {
                type = TypeOf(e.Name, ctx);
                if (type == null) { Log.Write("XAML: unknown element " + e.Name); return null; }
                if (e.Name.NamespaceName == X && type.IsPrimitive || type == typeof(string) || type == typeof(TimeSpan))
                    return Convert(e.Value.Trim(), type, ctx);
                if (type.IsValueType && !e.HasElements && !e.HasAttributes) return Convert(e.Value.Trim(), type, ctx);
                if (typeof(FrameworkTemplate).IsAssignableFrom(type)) return Template(e, ctx, type);
                try { o = Activator.CreateInstance(type, true); }
                catch (Exception x) { Log.Write("XAML: cannot make " + type.Name + ": " + (x.InnerException ?? x).Message); throw (x.InnerException ?? x); }
            }
            if (o is FrameworkElement fe && ctx.TemplatedParent != null) fe.TemplatedParent = ctx.TemplatedParent;
            if (o is Setter setter) { BuildSetter(e, setter, ctx); return o; }
            ctx.Stack.Add(o);
            try
            {
                // the name first, the style next (other values override it), then the rest in order
                foreach (var a in e.Attributes().OrderBy(a => a.Name.LocalName == "Name" ? 0 : a.Name.LocalName == "Style" ? 1 : 2))
                {
                    CurrentElement = e;
                    if (a.IsNamespaceDeclaration || Ignored(a.Name, ctx)) continue;
                    if (a.Name.NamespaceName == X)
                    {
                        if (a.Name.LocalName == "Name") Name(o, a.Value, ctx);
                        continue;   // x:Class, x:Key (the parent's), x:Uid...
                    }
                    if (a.Name.LocalName == "Name" && a.Name.NamespaceName.Length == 0) Name(o, a.Value, ctx);
                    try { Attribute(o, type, a, ctx); }
                    catch (Exception x) { Log.Write("XAML: " + type.Name + "." + a.Name.LocalName + "=\"" + a.Value + "\": " + (x.InnerException ?? x).Message); }
                }
                Children(e, o, type, ctx);
            }
            finally { ctx.Stack.RemoveAt(ctx.Stack.Count - 1); }
            return o;
        }

        /* <Setter Property="P" Value="v"/>: P of the style's target type, v as P's type */
        static void BuildSetter(XElement e, Setter setter, Context ctx)
        {
            var style = ctx.Stack.LastOrDefault(x => x is Style) as Style;
            Type target = style?.TargetType;
            var pa = e.Attribute("Property");
            if (pa != null)
            {
                CurrentElement = e;
                string pn = pa.Value;
                int colon = pn.IndexOf(':');
                if (colon > 0)
                {
                    // (prefix:Owner.Property) of another namespace
                    var ns = e.GetNamespaceOfPrefix(pn.Substring(0, colon).TrimStart('('));
                    string rest = pn.Substring(colon + 1).TrimEnd(')');
                    int dot = rest.IndexOf('.');
                    var owner = ns != null && dot > 0 ? TypeOf(ns + rest.Substring(0, dot), ctx) : null;
                    setter.Property = owner != null ? Dp(owner, rest.Substring(dot + 1)) : null;
                }
                else setter.Property = SetterProperty(pn.Trim('(', ')'), target);
                if (setter.Property == null) Log.Write("XAML: setter property " + pn + " of " + target?.Name + " not found");
            }
            var va = e.Attribute("Value");
            Type vt = setter.Property?.PropertyType ?? typeof(object);
            if (va != null)
            {
                string v = va.Value;
                setter.Value = v.StartsWith("{") && !v.StartsWith("{}") ? Extension(v, ctx, vt) : Convert(v.StartsWith("{}") ? v.Substring(2) : v, vt, ctx);
            }
            foreach (var c in e.Elements())
            {
                if (Ignored(c.Name, ctx)) continue;
                if (c.Name.LocalName.EndsWith(".Value"))
                {
                    var inner = c.Elements().FirstOrDefault();
                    if (inner != null) setter.Value = Build(inner, ctx, null);
                    else if (!string.IsNullOrWhiteSpace(c.Value)) setter.Value = Convert(c.Value.Trim(), vt, ctx);
                }
            }
        }

        static void Name(object o, string name, Context ctx)
        {
            ctx.Names.Register(name, o);
            if (o is FrameworkElement fe) fe.Name = name;
            else if (o is DependencyObject && o.GetType().GetProperty("Name") is PropertyInfo p && p.CanWrite && p.PropertyType == typeof(string))
                try { p.SetValue(o, name); } catch { }
        }

        static void Attribute(object o, Type type, XAttribute a, Context ctx)
        {
            string name = a.Name.LocalName, value = a.Value;
            int dot = name.IndexOf('.');
            if (dot > 0 || a.Name.NamespaceName.Length > 0 && !presentation.Contains(a.Name.NamespaceName))
            {
                // an attached property: Owner.Property (Grid.Row, shell:SystemTray.IsVisible)
                string ownerName = dot > 0 ? name.Substring(0, dot) : type.Name, prop = dot > 0 ? name.Substring(dot + 1) : name;
                var owner = a.Name.NamespaceName.Length > 0 ? TypeOf(XName.Get(ownerName, a.Name.NamespaceName), ctx) : BuiltIn(ownerName);
                owner ??= TypeOf(XName.Get(ownerName, a.Parent.Name.NamespaceName), ctx);
                if (owner == null) { Log.Write("XAML: unknown owner of " + name); return; }
                if (owner.IsAssignableFrom(type) && type.GetProperty(prop) != null) { Set(o, type, prop, value, ctx); return; }
                SetAttached(o, owner, prop, value, ctx);
                return;
            }
            Set(o, type, name, value, ctx);
        }

        static void SetAttached(object o, Type owner, string prop, object value, Context ctx)
        {
            var setter = owner.GetMethod("Set" + prop, BindingFlags.Public | BindingFlags.Static);
            var dp = Dp(owner, prop);
            if (value is string s && s.StartsWith("{") && !s.StartsWith("{}") && o is DependencyObject d0 && dp != null)
            {
                var ext = Extension(s, ctx, dp.PropertyType);
                if (ext is Binding b) { d0.SetValue(dp, b); return; }
                value = ext;
            }
            if (setter != null)
            {
                var pt = setter.GetParameters()[1].ParameterType;
                var v = value is string str ? Convert(str, pt, ctx) : value;
                setter.Invoke(null, new[] { o, v });
                return;
            }
            if (dp != null && o is DependencyObject d)
            {
                d.SetValue(dp, value is string str ? Convert(str, dp.PropertyType, ctx) : value);
                return;
            }
            Log.Write("XAML: no attached property " + owner.Name + "." + prop);
        }

        /* the dependency property NAME of a type (or its bases) */
        internal static DependencyProperty Dp(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name + "Property", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                if (f != null && f.GetValue(null) is DependencyProperty dp) return dp;
            }
            return null;
        }

        static void Set(object o, Type type, string name, string value, Context ctx)
        {
            // an event: wired to the root's method of that name
            var ev = type.GetEvent(name);
            if (ev != null)
            {
                if (ctx.Root == null) return;
                var m = FindMethod(ctx.Root.GetType(), value, ev.EventHandlerType);
                if (m == null) { Log.Write("XAML: no handler " + value + " for " + name); return; }
                ev.AddEventHandler(o, Delegate.CreateDelegate(ev.EventHandlerType, m.IsStatic ? null : ctx.Root, m));
                return;
            }
            var p = Property(type, name);
            var dp = o is DependencyObject ? Dp(type, name) : null;
            Type pt = p?.PropertyType ?? dp?.PropertyType;
            if (pt == null) { Log.Write("XAML: " + type.Name + " has no property " + name); return; }
            object v;
            if (value.StartsWith("{") && !value.StartsWith("{}"))
            {
                v = Extension(value, ctx, pt);
                if (v is Binding b)
                {
                    if (dp != null && o is DependencyObject d) d.SetValue(dp, b);
                    else Log.Write("XAML: binding on " + type.Name + "." + name + " (not a dependency property)");
                    return;
                }
                if (v != null && !pt.IsInstanceOfType(v) && v is string vs) v = Convert(vs, pt, ctx);
            }
            else v = Convert(value.StartsWith("{}") ? value.Substring(2) : value, pt, ctx);
            Assign(o, p, dp, v);
        }

        static PropertyInfo Property(Type type, string name)
        {
            try { return type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance); }
            catch (AmbiguousMatchException) { return type.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(x => x.Name == name && x.DeclaringType == type) ?? type.GetProperties().First(x => x.Name == name); }
        }

        static void Assign(object o, PropertyInfo p, DependencyProperty dp, object v)
        {
            if (p != null && p.CanWrite && p.GetSetMethod() != null) { p.SetValue(o, v); return; }
            if (dp != null && o is DependencyObject d) { d.SetValue(dp, v); return; }
            if (p != null && p.CanWrite) { p.SetValue(o, v); return; }
            Log.Write("XAML: cannot set " + o.GetType().Name + "." + (p?.Name ?? dp?.Name));
        }

        static MethodInfo FindMethod(Type t, string name, Type handler)
        {
            var pars = handler.GetMethod("Invoke").GetParameters();
            for (; t != null; t = t.BaseType)
                foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    if (m.Name == name && m.GetParameters().Length == pars.Length) return m;
            return null;
        }

        /* {StaticResource k}, {Binding ...}, {TemplateBinding P}, {x:Null}, {x:Type T}, {RelativeSource Self} */
        static object Extension(string s, Context ctx, Type want)
        {
            s = s.Trim();
            if (!s.StartsWith("{") || !s.EndsWith("}")) return s;
            string body = s.Substring(1, s.Length - 2).Trim();
            int sp = body.IndexOfAny(new[] { ' ', ',' });
            string kind = sp < 0 ? body : body.Substring(0, sp), args = sp < 0 ? "" : body.Substring(sp + 1).Trim();
            int colon = kind.IndexOf(':');
            if (colon >= 0) kind = kind.Substring(colon + 1);
            var (positional, named) = Args(args);
            switch (kind)
            {
                case "Null": case "NullExtension": return null;
                case "StaticResource":
                    {
                        string key = positional.FirstOrDefault() ?? (named.TryGetValue("ResourceKey", out var k) ? k : "");
                        var v = Find(key, ctx);
                        if (v == null) Log.Write("XAML: no resource " + key);
                        return v;
                    }
                case "Type": return TypeName(positional.FirstOrDefault() ?? named.GetValueOrDefault("TypeName"), ctx);
                case "RelativeSource":
                    return new RelativeSource((positional.FirstOrDefault() ?? named.GetValueOrDefault("Mode")) == "TemplatedParent" ? RelativeSourceMode.TemplatedParent : RelativeSourceMode.Self);
                case "TemplateBinding":
                    {
                        string prop = positional.FirstOrDefault() ?? named.GetValueOrDefault("Property");
                        return new Binding(prop) { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) };
                    }
                case "Binding":
                    {
                        var b = new Binding(positional.FirstOrDefault() ?? "");
                        foreach (var kv in named)
                        {
                            string v = kv.Value;
                            object Ext() => v.StartsWith("{") ? Extension(v, ctx, typeof(object)) : v;
                            switch (kv.Key)
                            {
                                case "Path": b.Path = new PropertyPath(v); break;
                                case "Mode": b.Mode = (BindingMode)Enum.Parse(typeof(BindingMode), v, true); break;
                                case "Converter": b.Converter = Ext() as IValueConverter; break;
                                case "ConverterParameter": b.ConverterParameter = Ext(); break;
                                case "ElementName": b.ElementName = v; break;
                                case "Source": b.Source = Ext(); break;
                                case "RelativeSource": b.RelativeSource = Ext() as RelativeSource; break;
                                case "StringFormat": b.StringFormat = v.Trim('\''); break;
                                case "FallbackValue": b.FallbackValue = Ext(); break;
                                case "TargetNullValue": b.TargetNullValue = Ext(); break;
                            }
                        }
                        return b;
                    }
                default:
                    Log.Write("XAML: markup extension " + kind + " not known");
                    return null;
            }
        }

        static (List<string>, Dictionary<string, string>) Args(string args)
        {
            var pos = new List<string>(); var named = new Dictionary<string, string>();
            int depth = 0, start = 0;
            var parts = new List<string>();
            for (int i = 0; i <= args.Length; i++)
            {
                if (i == args.Length || (args[i] == ',' && depth == 0)) { parts.Add(args.Substring(start, i - start).Trim()); start = i + 1; continue; }
                if (args[i] == '{') depth++;
                else if (args[i] == '}') depth--;
            }
            foreach (var p in parts)
            {
                if (p.Length == 0) continue;
                int eq = -1, d = 0;
                for (int i = 0; i < p.Length; i++) { if (p[i] == '{') d++; else if (p[i] == '}') d--; else if (p[i] == '=' && d == 0) { eq = i; break; } }
                if (eq > 0) named[p.Substring(0, eq).Trim()] = p.Substring(eq + 1).Trim();
                else pos.Add(p);
            }
            return (pos, named);
        }

        /* a resource by key: the objects being built (inner first), the application's, the phone's theme */
        static object Find(object key, Context ctx)
        {
            for (int i = ctx.Stack.Count - 1; i >= 0; i--)
            {
                var o = ctx.Stack[i];
                if (o is ResourceDictionary rd && rd.TryFind(key, out var v)) return v;
                if (o is FrameworkElement fe && fe.ResourcesIfAny != null && fe.ResourcesIfAny.TryFind(key, out v)) return v;
                if (o is Application app && app.Resources.TryFind(key, out v)) return v;
            }
            if (ctx.TemplatedParent != null) { var v = ctx.TemplatedParent.FindResource(key); if (v != null) return v; }
            return Application.FindAppResource(key);
        }

        static Type TypeName(string name, Context ctx)
        {
            if (string.IsNullOrEmpty(name)) return null;
            int colon = name.IndexOf(':');
            if (colon < 0) return BuiltIn(name);
            // the prefix of the element being built
            return CurrentElement?.GetNamespaceOfPrefix(name.Substring(0, colon)) is XNamespace ns ? TypeOf(ns + name.Substring(colon + 1), ctx) : null;
        }
        [ThreadStatic] static XElement CurrentElement;

        /* the child elements: property elements (Type.Property), then content */
        static void Children(XElement e, object o, Type type, Context ctx)
        {
            var content = new List<object>();
            foreach (var node in e.Nodes())
            {
                if (node is XText t)
                {
                    string text = t.Value;
                    if (!string.IsNullOrWhiteSpace(text)) content.Add(System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " "));
                    continue;
                }
                if (!(node is XElement c) || Ignored(c.Name, ctx)) continue;
                CurrentElement = c;
                int dot = c.Name.LocalName.IndexOf('.');
                if (dot > 0)
                {
                    PropertyElement(c, o, type, c.Name.LocalName.Substring(0, dot), c.Name.LocalName.Substring(dot + 1), ctx);
                    continue;
                }
                var child = Build(c, ctx, null);
                if (child != null || c.Name.LocalName == "Null") content.Add(Keyed(c, child, ctx));
            }
            if (content.Count > 0) Content(o, type, content, ctx);
        }

        /* an object with its x:Key, for dictionaries */
        sealed class KeyedItem { public object Key, Value; }
        static object Keyed(XElement c, object child, Context ctx)
        {
            var k = c.Attribute(XName.Get("Key", X)) ?? c.Attribute(XName.Get("Name", X));
            if (k != null) return new KeyedItem { Key = k.Value, Value = child };
            if (child is Style st && st.TargetType != null) return new KeyedItem { Key = st.TargetType, Value = child };
            if (child is DataTemplate) { var dt = c.Attribute("DataType"); if (dt != null) return new KeyedItem { Key = dt.Value, Value = child }; }
            return child;
        }

        static void PropertyElement(XElement c, object o, Type type, string ownerName, string prop, Context ctx)
        {
            var owner = TypeOf(XName.Get(ownerName, c.Name.NamespaceName), ctx) ?? BuiltIn(ownerName);
            var items = new List<object>();
            string text = null;
            foreach (var node in c.Nodes())
            {
                if (node is XText t) { if (!string.IsNullOrWhiteSpace(t.Value)) text = t.Value.Trim(); continue; }
                if (node is XElement ce && !Ignored(ce.Name, ctx)) { CurrentElement = ce; items.Add(Keyed(ce, Build(ce, ctx, null), ctx)); }
            }
            if (owner != null && !owner.IsAssignableFrom(type))
            {
                // attached: <VisualStateManager.VisualStateGroups>, <Grid.Row>...
                var getter = owner.GetMethod("Get" + prop, BindingFlags.Public | BindingFlags.Static);
                if (getter != null && typeof(IList).IsAssignableFrom(getter.ReturnType))
                {
                    var list = getter.Invoke(null, new[] { o }) as IList;
                    if (list != null) { foreach (var i in items) list.Add(Unkey(i)); return; }
                }
                if (items.Count == 1) SetAttached(o, owner, prop, Unkey(items[0]), ctx);
                else if (text != null) SetAttached(o, owner, prop, text, ctx);
                return;
            }
            var p = Property(type, prop);
            var dp = o is DependencyObject ? Dp(type, prop) : null;
            if (p == null && dp == null) { Log.Write("XAML: " + type.Name + " has no property " + prop); return; }
            Type pt = p?.PropertyType ?? dp.PropertyType;
            object current = p != null && p.CanRead ? SafeGet(p, o) : null;
            // a collection or dictionary the property already has: the items go in it
            if (items.Count > 0 && current != null && !(items.Count == 1 && pt.IsInstanceOfType(Unkey(items[0])) && !(current is IList) && !(current is IDictionary)))
            {
                if (current is ResourceDictionary rd && items.Count == 1 && Unkey(items[0]) is ResourceDictionary given)
                {
                    if (p.CanWrite) { p.SetValue(o, given); return; }
                }
                if (AddItems(current, items)) return;
            }
            if (items.Count == 1) { Assign(o, p, dp, Unkey(items[0])); return; }
            if (items.Count == 0 && text != null) { Assign(o, p, dp, Convert(text, pt, ctx)); return; }
            if (items.Count > 1 && Activator.CreateInstance(pt) is IList newList) { foreach (var i in items) newList.Add(Unkey(i)); Assign(o, p, dp, newList); }
        }
        static object SafeGet(PropertyInfo p, object o) { try { return p.GetValue(o); } catch { return null; } }
        static object Unkey(object i) => i is KeyedItem k ? k.Value : i;

        static bool AddItems(object target, List<object> items)
        {
            if (target is ResourceDictionary rd)
            {
                foreach (var i in items)
                {
                    if (i is KeyedItem k) rd[k.Key] = k.Value;
                    else if (i is ResourceDictionary md) rd.MergedDictionaries.Add(md);
                    else Log.Write("XAML: a resource with no key");
                }
                return true;
            }
            if (target is IDictionary d) { foreach (var i in items) if (i is KeyedItem k) d[k.Key] = k.Value; return true; }
            if (target is IList l) { foreach (var i in items) l.Add(Unkey(i)); return true; }
            var add = target.GetType().GetMethod("Add", new[] { typeof(object) }) ?? target.GetType().GetMethods().FirstOrDefault(m => m.Name == "Add" && m.GetParameters().Length == 1);
            if (add != null) { foreach (var i in items) add.Invoke(target, new[] { Unkey(i) }); return true; }
            return false;
        }

        /* the property the element's content goes to */
        static string ContentName(Type t)
        {
            for (var b = t; b != null; b = b.BaseType)
            {
                var attr = b.GetCustomAttributes(false).FirstOrDefault(a => a.GetType().Name == "ContentPropertyAttribute");
                if (attr != null && attr.GetType().GetProperty("Name")?.GetValue(attr) is string n && n.Length > 0) return n;
                switch (b.FullName)
                {
                    case "System.Windows.Controls.Panel": return "Children";
                    case "System.Windows.Controls.ContentControl": case "System.Windows.Controls.UserControl": case "System.Windows.Controls.ContentPresenter": return "Content";
                    case "System.Windows.Controls.Border": case "System.Windows.Controls.Primitives.Popup": case "System.Windows.Controls.Viewbox": return "Child";
                    case "System.Windows.Controls.TextBlock": case "System.Windows.Documents.Span": case "System.Windows.Documents.Paragraph": return "Inlines";
                    case "System.Windows.Documents.Run": return "Text";
                    case "System.Windows.Controls.ItemsControl": return "Items";
                    case "System.Windows.Style": return "Setters";
                    case "System.Windows.Media.Animation.Storyboard": return "Children";
                    case "System.Windows.Media.TransformGroup": return "Children";
                    case "System.Windows.Media.GradientBrush": return "GradientStops";
                    case "System.Windows.VisualStateGroup": return "States";
                    case "System.Windows.VisualState": return "Storyboard";
                    case "System.Windows.Setter": return "Value";
                    case "System.Windows.EventTrigger": return "Actions";
                    case "System.Windows.Media.Animation.BeginStoryboard": return "Storyboard";
                    case "System.Windows.Media.GeometryGroup": return "Children";
                    case "Microsoft.Phone.Shell.ApplicationBar": return "Buttons";
                    case "System.Windows.Controls.RichTextBox": return "Blocks";
                }
                if (b.Name.EndsWith("UsingKeyFrames")) return "KeyFrames";
            }
            return null;
        }

        static void Content(object o, Type type, List<object> content, Context ctx)
        {
            if (o is ResourceDictionary rd) { AddItems(rd, content); return; }
            string name = ContentName(type);
            if (name == null)
            {
                if (o is IList l) { foreach (var i in content) l.Add(Unkey(i)); return; }
                if (o is IDictionary d) { AddItems(d, content); return; }
                Log.Write("XAML: " + type.Name + " takes no content");
                return;
            }
            if (o is System.Windows.Controls.TextBlock t)
            {
                foreach (var i in content)
                {
                    if (i is string s) t.Inlines.Add(new System.Windows.Documents.Run { Text = s });
                    else if (Unkey(i) is System.Windows.Documents.Inline inl) t.Inlines.Add(inl);
                }
                return;
            }
            var p = Property(type, name);
            if (p == null) { Log.Write("XAML: " + type.Name + " has no content property " + name); return; }
            var current = p.CanRead ? SafeGet(p, o) : null;
            if ((current is IList || current is IDictionary) && !(content.Count == 1 && p.PropertyType.IsInstanceOfType(Unkey(content[0])) && p.CanWrite && !(current is IList)))
            {
                var items = content.Select(c => c is string s && current is IList && (current as IList).GetType().GetGenericArguments().FirstOrDefault() is Type it && it != typeof(object) && it != typeof(string) ? Convert(s, it, ctx) : c).ToList();
                if (AddItems(current, items)) return;
            }
            var v = Unkey(content[0]);
            if (v is string str && p.PropertyType != typeof(object) && p.PropertyType != typeof(string)) v = Convert(str, p.PropertyType, ctx);
            Assign(o, p, o is DependencyObject ? Dp(type, name) : null, v);
        }

        /* a template: its content made each time it is used (by its control, or LoadContent) */
        static object Template(XElement e, Context ctx, Type type)
        {
            var t = (FrameworkTemplate)Activator.CreateInstance(type, true);
            var body = e.Elements().FirstOrDefault(c => !Ignored(c.Name, ctx) && !c.Name.LocalName.Contains('.'));
            var root = ctx.Root; var asm = ctx.Assembly; var ign = new HashSet<string>(ctx.Ignorable);
            var outer = ctx.Stack.ToList();
            if (body != null)
                t.Factory = parent =>
                {
                    var c = new Context { Root = root, Assembly = asm, TemplatedParent = parent, Ignorable = ign };
                    c.Stack.AddRange(outer);
                    var o = Build(body, c, null);
                    if (o is FrameworkElement fe) fe.Names = c.Names;
                    return o as DependencyObject;
                };
            if (t is System.Windows.Controls.ControlTemplate ct && e.Attribute("TargetType") is XAttribute tt)
            {
                CurrentElement = e;
                try { ct.TargetType = TypeName(tt.Value, ctx); } catch { }
            }
            return t;
        }

        /* a value written as text, as the type wants it */
        public static object Convert(string s, Type t, object context)
        {
            var ctx = context as Context;
            if (t == typeof(string) || t == typeof(object)) return s;
            var u = Nullable.GetUnderlyingType(t);
            if (u != null) { if (s.Length == 0 || s == "{x:Null}") return null; t = u; }
            var inv = CultureInfo.InvariantCulture;
            if (t.IsEnum) return Enum.Parse(t, s.Replace("|", ","), true);
            if (t == typeof(bool)) return bool.Parse(s);
            if (t == typeof(double))
            {
                if (s == "Auto" || s == "NaN") return double.NaN;
                if (s == "Infinity") return double.PositiveInfinity;
                if (s == "-Infinity") return double.NegativeInfinity;
                return double.Parse(Unit(s), inv);
            }
            if (t == typeof(float)) return float.Parse(s, inv);
            if (t == typeof(int)) return int.Parse(s, inv);
            if (t == typeof(long)) return long.Parse(s, inv);
            if (t == typeof(byte)) return byte.Parse(s, inv);
            if (t == typeof(char)) return s.Length > 0 ? s[0] : '\0';
            if (t.IsPrimitive) return System.Convert.ChangeType(s, t, inv);
            if (t == typeof(Thickness)) { var n = Nums(s); return n.Length == 1 ? new Thickness(n[0]) : n.Length == 2 ? new Thickness(n[0], n[1], n[0], n[1]) : new Thickness(n[0], n[1], n[2], n[3]); }
            if (t == typeof(CornerRadius)) { var n = Nums(s); return n.Length == 1 ? new CornerRadius(n[0]) : new CornerRadius(n[0], n[1], n[2], n[3]); }
            if (t == typeof(GridLength))
            {
                if (s.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return GridLength.Auto;
                if (s.EndsWith("*")) return new GridLength(s.Length == 1 ? 1 : double.Parse(s.TrimEnd('*'), inv), GridUnitType.Star);
                return new GridLength(double.Parse(s, inv));
            }
            if (t == typeof(Color)) return ColorOf(s);
            if (t == typeof(Brush) || t == typeof(SolidColorBrush)) return new SolidColorBrush(ColorOf(s));
            if (t == typeof(Point)) { var n = Nums(s); return new Point(n[0], n[1]); }
            if (t == typeof(Size)) { var n = Nums(s); return new Size(n[0], n[1]); }
            if (t == typeof(Rect)) { var n = Nums(s); return new Rect(n[0], n[1], n[2], n[3]); }
            if (t == typeof(TimeSpan)) return TimeSpan.Parse(s, inv);
            if (t == typeof(Duration)) return s == "Automatic" ? Duration.Automatic : s == "Forever" ? Duration.Forever : new Duration(TimeSpan.Parse(s, inv));
            if (t == typeof(System.Windows.Media.Animation.KeyTime))
                return s == "Uniform" ? System.Windows.Media.Animation.KeyTime.Uniform : System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.Parse(s, inv));
            if (t == typeof(System.Windows.Media.Animation.RepeatBehavior))
            {
                if (s == "Forever") return System.Windows.Media.Animation.RepeatBehavior.Forever;
                if (s.EndsWith("x")) return new System.Windows.Media.Animation.RepeatBehavior(double.Parse(s.TrimEnd('x'), inv));
                return new System.Windows.Media.Animation.RepeatBehavior(TimeSpan.Parse(s, inv));
            }
            if (t == typeof(FontFamily)) return new FontFamily(s);
            if (t == typeof(FontWeight)) return typeof(FontWeights).GetProperty(s, BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase)?.GetValue(null) ?? FontWeights.Normal;
            if (t == typeof(FontStyle)) return s.Equals("Italic", StringComparison.OrdinalIgnoreCase) || s.Equals("Oblique", StringComparison.OrdinalIgnoreCase) ? FontStyles.Italic : FontStyles.Normal;
            if (t == typeof(FontStretch)) return typeof(FontStretches).GetProperty(s, BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase)?.GetValue(null) ?? FontStretches.Normal;
            if (t == typeof(Uri)) return new Uri(s, UriKind.RelativeOrAbsolute);
            if (t == typeof(ImageSource) || t == typeof(System.Windows.Media.Imaging.BitmapSource) || t == typeof(System.Windows.Media.Imaging.BitmapImage))
                return new System.Windows.Media.Imaging.BitmapImage(new Uri(s, UriKind.RelativeOrAbsolute));
            if (t == typeof(Type)) return ctx != null ? TypeName(s, ctx) : BuiltIn(s);
            if (t == typeof(DependencyProperty)) return null;   // a setter's property: the style's loader names it
            if (t == typeof(CacheMode)) return new BitmapCache();
            if (t == typeof(Transform) || t == typeof(GeneralTransform)) { var n = Nums(s); return n.Length == 6 ? new MatrixTransform { Matrix = new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]) } : null; }
            if (t == typeof(Geometry) && s.Length > 0) return PathData(s);
            if (t == typeof(System.Windows.Input.InputScope))
            {
                var scope = new System.Windows.Input.InputScope();
                if (Enum.TryParse<System.Windows.Input.InputScopeNameValue>(s, true, out var nv)) scope.Names.Add(new System.Windows.Input.InputScopeName { NameValue = nv });
                return scope;
            }
            if (t == typeof(System.Windows.Input.Cursor) || t == typeof(System.Windows.Markup.XmlLanguage)) return null;
            if (t == typeof(DoubleCollection)) { var dc = new DoubleCollection(); foreach (var d in Nums(s)) dc.Add(d); return dc; }
            if (t == typeof(PointCollection)) { var pc = new PointCollection(); var n = Nums(s); for (int i = 0; i + 1 < n.Length; i += 2) pc.Add(new Point(n[i], n[i + 1])); return pc; }
            if (t == typeof(TextDecorationCollection)) return s.Equals("Underline", StringComparison.OrdinalIgnoreCase) ? TextDecorations.Underline : null;
            if (t == typeof(PropertyPath)) return new PropertyPath(s);
            Log.Write("XAML: no conversion of \"" + s + "\" to " + t.Name);
            return t.IsValueType ? Activator.CreateInstance(t) : null;
        }
        static string Unit(string s) => s.EndsWith("px") ? s.Substring(0, s.Length - 2) : s;
        static double[] Nums(string s) => s.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();

        static Color ColorOf(string s)
        {
            s = s.Trim();
            if (s.StartsWith("#"))
            {
                string h = s.Substring(1);
                if (h.Length == 3 || h.Length == 4) h = string.Concat(h.Select(c => new string(c, 2)));
                uint v = uint.Parse(h, NumberStyles.HexNumber);
                if (h.Length == 6) v |= 0xFF000000;
                return Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            }
            if (s.StartsWith("sc#")) return Colors.Black;
            var named = System.Drawing.Color.FromName(s);
            if (named.IsKnownColor || named.A != 0 || s.Equals("Transparent", StringComparison.OrdinalIgnoreCase))
                return Color.FromArgb(named.A, named.R, named.G, named.B);
            Log.Write("XAML: colour " + s + " not known");
            return Colors.Black;
        }

        /* path markup: kept as the rectangle it covers (the renderer draws paths as their bounds' fill) */
        static Geometry PathData(string s)
        {
            var nums = System.Text.RegularExpressions.Regex.Matches(s, @"-?\d*\.?\d+(?:[eE][-+]?\d+)?").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
            if (nums.Count < 2) return null;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i + 1 < nums.Count; i += 2) { minX = Math.Min(minX, nums[i]); maxX = Math.Max(maxX, nums[i]); minY = Math.Min(minY, nums[i + 1]); maxY = Math.Max(maxY, nums[i + 1]); }
            return new RectangleGeometry { Rect = new Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY)) };
        }

        /* a style's setter: Property="Name" or "Owner.Name" of the style's target type */
        internal static DependencyProperty SetterProperty(string name, Type target)
        {
            int dot = name.IndexOf('.');
            if (dot > 0) { var owner = BuiltIn(name.Substring(0, dot)) ?? target; return Dp(owner, name.Substring(dot + 1)); }
            return target != null ? Dp(target, name) : null;
        }
    }
}

namespace System.Windows.Markup
{
    public static partial class XamlReader
    {
        public static object Load(string xaml) => WinePogue.Phone.Xaml.Load(xaml);
        public static object LoadWithInitialTemplateValidation(string xaml) => WinePogue.Phone.Xaml.Load(xaml);
    }

    public sealed partial class ContentPropertyAttribute : Attribute
    {
        readonly string name;
        public ContentPropertyAttribute(string name) { this.name = name; }
        public string Name => name;
    }
}
