// The Silverlight application: its XAML-loaded resources and lifetime objects, its root visual, the app's files and
// resources (Application.GetResourceStream, "/App;component/..." URIs), and the phone's theme resources.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Resources;
using WinePogue.Phone;

namespace System.Windows
{
    public partial class Application
    {
        static Application current;
        UIElement root;
        ResourceDictionary resources;
        readonly List<object> lifetime = new List<object>();
        readonly Interop.SilverlightHost host = new Interop.SilverlightHost();

        public Application()
        {
            if (current == null) current = this;
        }
        public static Application Current => current;

        public ResourceDictionary Resources { get => resources ??= new ResourceDictionary(); set => resources = value; }
        public UIElement RootVisual
        {
            get => root;
            set
            {
                if (root != null && root != value) throw new InvalidOperationException("the root visual is set once");
                root = value;
                Layout.Dirty();
            }
        }
        public Window MainWindow => null;
        public IList ApplicationLifetimeObjects => lifetime;
        public Interop.SilverlightHost Host => host;
        public InstallState InstallState => InstallState.Installed;
        public bool IsRunningOutOfBrowser => true;
        public bool HasElevatedPermissions { get => true; set { } }

        public event StartupEventHandler Startup;
        public event EventHandler Exit;
        public event EventHandler<ApplicationUnhandledExceptionEventArgs> UnhandledException;

        public bool Install() => false;
        public void CheckAndDownloadUpdateAsync() { }
        public static void OnPlatformAssemblyUnhandledException(Exception e, bool recoverable) => Log.Write("platform: " + e);

        /* the app ends: what Silverlight's Terminate does on the phone */
        public void Terminate() => AppHost.Quit?.Invoke();

        internal void RaiseStartup()
        {
            foreach (var o in lifetime.ToArray())
            {
                try { (o as IApplicationLifetimeAware)?.Starting(); } catch (Exception e) { Log.Write("Starting: " + e); }
                try { (o as IApplicationService)?.StartService(new ApplicationServiceContext()); } catch (Exception e) { Log.Write("StartService " + o.GetType().Name + ": " + e); throw; }
            }
            Startup?.Invoke(this, new StartupEventArgs());
            foreach (var o in lifetime.ToArray())
                try { (o as IApplicationLifetimeAware)?.Started(); } catch (Exception e) { Log.Write("Started: " + e); }
        }
        internal void RaiseExit()
        {
            foreach (var o in lifetime.ToArray()) try { (o as IApplicationLifetimeAware)?.Exiting(); } catch { }
            try { Exit?.Invoke(this, EventArgs.Empty); } catch (Exception e) { Log.Write("Exit: " + e); }
            foreach (var o in lifetime.ToArray()) { try { (o as IApplicationService)?.StopService(); } catch { } try { (o as IApplicationLifetimeAware)?.Exited(); } catch { } }
        }

        /* an exception the app didn't catch: its UnhandledException handler may take it; false: the app ends */
        internal static bool ReportUnhandled(Exception e)
        {
            if (e is TargetInvocationException t && t.InnerException != null) e = t.InnerException;
            Log.Write("unhandled exception: " + e);
            var app = current;
            if (app?.UnhandledException == null) return false;
            var args = new ApplicationUnhandledExceptionEventArgs(e, false);
            try { app.UnhandledException(app, args); }
            catch (Exception x) { Log.Write("UnhandledException handler: " + x); return false; }
            return args.Handled;
        }

        internal static object FindAppResource(object key)
        {
            if (current?.resources != null && current.resources.TryFind(key, out var v)) return v;
            return Theme.Resource(key);
        }

        public static void LoadComponent(object component, Uri resourceLocator)
        {
            if (component == null || resourceLocator == null) throw new ArgumentNullException();
            var (asm, path) = WinePogue.Phone.Resources.Component(resourceLocator, component.GetType().Assembly);
            using var s = WinePogue.Phone.Resources.FromAssembly(asm, path);
            if (s == null) throw new ArgumentException("no XAML at " + resourceLocator);
            string xaml = new StreamReader(s).ReadToEnd();
            Xaml.LoadInto(component, xaml, asm);
        }

        public static StreamResourceInfo GetResourceStream(StreamResourceInfo zipPackageStreamResourceInfo, Uri uriResource)
        {
            if (zipPackageStreamResourceInfo?.Stream == null || uriResource == null) return null;
            try
            {
                var zip = new System.IO.Compression.ZipArchive(zipPackageStreamResourceInfo.Stream, System.IO.Compression.ZipArchiveMode.Read, true);
                string want = uriResource.OriginalString.TrimStart('/').Replace('\\', '/');
                var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, want, StringComparison.OrdinalIgnoreCase));
                if (entry == null) return null;
                var ms = new MemoryStream();
                using (var es = entry.Open()) es.CopyTo(ms);
                ms.Position = 0;
                return new StreamResourceInfo(ms, null);
            }
            catch (Exception e) { Log.Write("GetResourceStream (zip) " + uriResource + ": " + e.Message); return null; }
        }
        public static StreamResourceInfo GetResourceStream(Uri uriResource)
        {
            if (uriResource == null) throw new ArgumentNullException(nameof(uriResource));
            var s = WinePogue.Phone.Resources.Open(uriResource);
            return s == null ? null : new StreamResourceInfo(s, ContentType(uriResource.OriginalString));
        }
        static string ContentType(string p)
        {
            string ext = Path.GetExtension(p).ToLowerInvariant();
            return ext switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".xaml" => "application/xaml+xml", ".xml" => "text/xml", ".wav" => "audio/wav", ".mp3" => "audio/mpeg", _ => null };
        }
    }

    public partial class ApplicationUnhandledExceptionEventArgs : EventArgs
    {
        readonly Exception ex;
        public ApplicationUnhandledExceptionEventArgs(Exception ex, bool handled) { this.ex = ex; Handled = handled; }
        public Exception ExceptionObject => ex;
        public bool Handled { get; set; }
    }
    public partial class ApplicationServiceContext
    {
        internal ApplicationServiceContext() { }
        public Dictionary<string, string> ApplicationInitParams { get; } = new Dictionary<string, string>();
    }
    public sealed partial class StartupEventArgs : EventArgs
    {
        internal StartupEventArgs() { }
        public IDictionary<string, string> InitParams { get; } = new Dictionary<string, string>();
    }

    public sealed partial class Deployment : DependencyObject
    {
        static Deployment current;
        public Deployment() { }
        public static Deployment Current => current ??= new Deployment();
        public static void SetCurrentApplication(Application application) { }
        public static void RegisterAssembly(Assembly assembly) { }
    }

    public partial class ResourceDictionary : DependencyObject, IDictionary<object, object>, IDictionary
    {
        readonly Dictionary<object, object> items = new Dictionary<object, object>();
        PresentationFrameworkCollection<ResourceDictionary> merged;
        Uri source;

        public ResourceDictionary() { }
        public Uri Source
        {
            get => source;
            set
            {
                source = value;
                if (value == null) return;
                try
                {
                    var (asm, path) = WinePogue.Phone.Resources.Component(value, WinePogue.Phone.Resources.EntryAssembly);
                    using var s = WinePogue.Phone.Resources.FromAssembly(asm, path) ?? WinePogue.Phone.Resources.Open(value);
                    if (s != null) Xaml.LoadInto(this, new StreamReader(s).ReadToEnd(), asm);
                    else Log.Write("resource dictionary " + value + " not found");
                }
                catch (Exception e) { Log.Write("resource dictionary " + value + ": " + e.Message); }
            }
        }
        public PresentationFrameworkCollection<ResourceDictionary> MergedDictionaries => merged ??= new PlainCollection<ResourceDictionary>();

        internal bool TryFind(object key, out object value)
        {
            if (key != null && items.TryGetValue(key, out value)) return true;
            if (merged != null)
                for (int i = merged.Count - 1; i >= 0; i--)
                    if (merged[i].TryFind(key, out value)) return true;
            value = null;
            return false;
        }

        public object this[object key] { get => TryFind(key, out var v) ? v : null; set => items[key] = value; }
        public bool IsReadOnly => false;
        public int Count => items.Count;
        ICollection<object> IDictionary<object, object>.Keys => items.Keys;
        ICollection<object> IDictionary<object, object>.Values => items.Values;
        object IDictionary<object, object>.this[object key] { get => this[key]; set => this[key] = value; }
        int ICollection<KeyValuePair<object, object>>.Count => items.Count;
        bool ICollection<KeyValuePair<object, object>>.IsReadOnly => false;
        public bool IsFixedSize => false;
        public ICollection Keys => items.Keys;
        public ICollection Values => items.Values;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => items;

        public void Add(string key, object value) => Add((object)key, value);
        public void Remove(string key) => items.Remove(key);
        public void Clear() => items.Clear();
        void IDictionary<object, object>.Add(object key, object value) => Add(key, value);
        bool IDictionary<object, object>.ContainsKey(object key) => Contains(key);
        bool IDictionary<object, object>.Remove(object key) => items.Remove(key);
        bool IDictionary<object, object>.TryGetValue(object key, out object value) => TryFind(key, out value);
        void ICollection<KeyValuePair<object, object>>.Add(KeyValuePair<object, object> item) => Add(item.Key, item.Value);
        void ICollection<KeyValuePair<object, object>>.Clear() => items.Clear();
        bool ICollection<KeyValuePair<object, object>>.Contains(KeyValuePair<object, object> item) => items.ContainsKey(item.Key);
        void ICollection<KeyValuePair<object, object>>.CopyTo(KeyValuePair<object, object>[] array, int arrayIndex) => ((ICollection<KeyValuePair<object, object>>)items).CopyTo(array, arrayIndex);
        bool ICollection<KeyValuePair<object, object>>.Remove(KeyValuePair<object, object> item) => items.Remove(item.Key);
        IEnumerator<KeyValuePair<object, object>> IEnumerable<KeyValuePair<object, object>>.GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
        public bool Contains(object key) => TryFind(key, out _);
        public void Add(object key, object value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (items.ContainsKey(key)) throw new ArgumentException("the dictionary already has " + key);
            items[key] = value;
        }
        public IDictionaryEnumerator GetEnumerator() => ((IDictionary)items).GetEnumerator();
        public void Remove(object key) => items.Remove(key);
        public void CopyTo(Array array, int index) => ((ICollection)items).CopyTo(array, index);
    }

    public sealed partial class Style : DependencyObject
    {
        SetterBaseCollection setters;
        public Style() { }
        public Style(Type targetType) { TargetType = targetType; }
        public Type TargetType { get; set; }
        public bool IsSealed => false;
        public SetterBaseCollection Setters => setters ??= new SetterBaseCollection();
        public Style BasedOn { get; set; }
        public void Seal() { }
        internal bool TryGet(DependencyProperty dp, out object v)
        {
            if (setters != null)
                for (int i = setters.Count - 1; i >= 0; i--)
                    if (setters[i] is Setter s && s.Property != null && (s.Property == dp || (s.Property.Name == dp.Name && s.Property.OwnerType.IsAssignableFrom(dp.OwnerType))))
                    { v = s.Value; return true; }
            v = null;
            return false;
        }
    }
    public abstract partial class SetterBase : DependencyObject { internal SetterBase() { } public bool IsSealed => false; }
    public sealed partial class Setter : SetterBase
    {
        public Setter() { }
        public Setter(DependencyProperty property, object value) { Property = property; Value = value; }
        public DependencyProperty Property { get; set; }
        public object Value { get; set; }
    }
}

namespace System.Windows.Interop
{
    public partial class SilverlightHost
    {
        readonly Content content = new Content();
        readonly Settings settings = new Settings();
        public SilverlightHost() { }
        public Uri Source => new Uri("file:///" + AppContext.BaseDirectory.Replace('\\', '/'));
        public bool IsLoaded => true;
        public Color Background => Colors.Black;
        public Settings Settings => settings;
        public Content Content => content;
        public IDictionary<string, string> InitParams { get; } = new Dictionary<string, string>();
        public string NavigationState { get; set; } = "";
        public bool IsVersionSupported(string versionStr) => true;
    }
    public sealed partial class Content
    {
        public Content() { }
        /* the phone's screen in its portrait size, as on the phone whatever the page's orientation */
        public double ActualWidth => 480;
        public double ActualHeight => 800;
        public double ZoomFactor => 1;
        public int ScaleFactor => 100;
        public bool IsFullScreen { get => true; set { } }
        public FullScreenOptions FullScreenOptions { get; set; }
    }
    public sealed partial class Settings
    {
        public Settings() { }
        public bool Windowless => false;
        public bool EnableHTMLAccess => false;
        public int MaxFrameRate { get; set; } = 60;
        public bool EnableFrameRateCounter { get; set; }
        public bool EnableCacheVisualization { get; set; }
        public bool EnableRedrawRegions { get; set; }
        public bool EnableGPUAcceleration => true;
        public bool EnableAutoZoom { get; set; }
    }
}

namespace System.Windows.Resources
{
    public partial class StreamResourceInfo
    {
        readonly Stream stream; readonly string type;
        public StreamResourceInfo(Stream stream, string contentType) { this.stream = stream; type = contentType; }
        public Stream Stream => stream;
        public string ContentType => type;
    }
}

namespace WinePogue.Phone
{
    /* what the host does for the application (set by the phone's frame loop) */
    public static class AppHost
    {
        public static Action Quit;
        public static void Started(System.Windows.Application app) => app.RaiseStartup();
        public static void Exiting(System.Windows.Application app) => app.RaiseExit();
        public static bool Unhandled(Exception e) => System.Windows.Application.ReportUnhandled(e);
    }

    /* the app's files (the .xap's content) and its assemblies' resources */
    public static class Resources
    {
        public static Assembly EntryAssembly;
        static readonly Dictionary<Assembly, Dictionary<string, byte[]>> cache = new Dictionary<Assembly, Dictionary<string, byte[]>>();

        /* "/Asm;component/a/b.xaml": the assembly and "a/b.xaml"; other URIs: the given assembly */
        public static (Assembly, string) Component(Uri uri, Assembly fallback)
        {
            string s = Uri.UnescapeDataString(uri.IsAbsoluteUri ? uri.AbsolutePath : uri.OriginalString).Replace('\\', '/');
            int c = s.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
            if (c >= 0)
            {
                string name = s.Substring(0, c).TrimStart('/');
                int semi = name.IndexOf(';'); if (semi >= 0) name = name.Substring(0, semi);
                Assembly asm = null;
                try { asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase)) ?? Assembly.Load(new AssemblyName(name)); }
                catch (Exception e) { Log.Write("assembly " + name + ": " + e.Message); }
                return (asm ?? fallback, s.Substring(c + 11));
            }
            return (fallback ?? EntryAssembly, s.TrimStart('/'));
        }

        public static Stream FromAssembly(Assembly asm, string path)
        {
            if (asm == null || path == null) return null;
            Dictionary<string, byte[]> res;
            lock (cache)
                if (!cache.TryGetValue(asm, out res))
                {
                    cache[asm] = res = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                    string name = asm.GetName().Name + ".g.resources";
                    try
                    {
                        using var s = asm.GetManifestResourceStream(name);
                        if (s != null)
                        {
                            using var reader = new System.Resources.ResourceReader(s);
                            var e = reader.GetEnumerator();
                            while (e.MoveNext())
                            {
                                byte[] data = e.Value switch
                                {
                                    Stream st => ReadAll(st),
                                    byte[] b => b,
                                    string str => System.Text.Encoding.UTF8.GetBytes(str),
                                    _ => null,
                                };
                                if (data != null) res[((string)e.Key).Replace('\\', '/')] = data;
                            }
                        }
                    }
                    catch (Exception x) { Log.Write("resources of " + asm.GetName().Name + ": " + x.Message); }
                }
            string key = Uri.UnescapeDataString(path).TrimStart('/').Replace('\\', '/');
            return res.TryGetValue(key, out var bytes) ? new MemoryStream(bytes, false) : null;
        }
        static byte[] ReadAll(Stream s) { var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray(); }

        /* a file of the app's package (case as on the phone: any) */
        public static string FilePath(Uri uri)
        {
            string s = uri.IsAbsoluteUri ? (uri.Scheme == "file" ? uri.LocalPath : uri.AbsolutePath) : uri.OriginalString;
            s = Uri.UnescapeDataString(s).Replace('\\', '/');
            if (uri.IsAbsoluteUri && uri.Scheme == "file" && File.Exists(s)) return s;
            int c = s.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
            if (c >= 0) s = s.Substring(c + 11);
            string rel = s.TrimStart('/');
            string dir = AppContext.BaseDirectory;
            string path = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path)) return path;
            // another case
            string cur = dir;
            foreach (var part in rel.Split('/'))
            {
                if (!Directory.Exists(cur)) return null;
                var hit = Directory.EnumerateFileSystemEntries(cur).FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase));
                if (hit == null) return null;
                cur = hit;
            }
            return File.Exists(cur) ? cur : null;
        }

        /* a picture, sound, XAML... by its URI in the app: an assembly's resource or a file of the package */
        public static Stream Open(Uri uri)
        {
            if (uri.IsAbsoluteUri && (uri.Scheme == "http" || uri.Scheme == "https")) return null;
            var (asm, path) = Component(uri, EntryAssembly);
            string orig = uri.OriginalString;
            bool component = orig.IndexOf(";component/", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!component)
            {
                var file = FilePath(uri);
                if (file != null) return File.OpenRead(file);
            }
            var s = FromAssembly(asm, path);
            if (s != null) return s;
            if (component) { var f = FilePath(uri); if (f != null) return File.OpenRead(f); }
            return null;
        }
    }

    public static partial class Theme
    {
        static Dictionary<string, object> resources;
        public static System.Windows.Media.SolidColorBrush Accent => accent ??= new System.Windows.Media.SolidColorBrush(Color.FromArgb(0xFF, 0x1B, 0xA1, 0xE2));
        static System.Windows.Media.SolidColorBrush accent;

        static SolidColorBrush B(uint c) => new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
        static System.Windows.Style TextStyle(string family, double size, Brush fg, Thickness margin)
        {
            var s = new System.Windows.Style(typeof(System.Windows.Controls.TextBlock));
            s.Setters.Add(new System.Windows.Setter(System.Windows.Controls.TextBlock.FontFamilyProperty, new FontFamily(family)));
            s.Setters.Add(new System.Windows.Setter(System.Windows.Controls.TextBlock.FontSizeProperty, size));
            s.Setters.Add(new System.Windows.Setter(System.Windows.Controls.TextBlock.ForegroundProperty, fg));
            s.Setters.Add(new System.Windows.Setter(System.Windows.FrameworkElement.MarginProperty, margin));
            return s;
        }

        /* the phone's built-in resources (its dark theme with the blue accent) */
        internal static object Resource(object key)
        {
            if (!(key is string k)) return null;
            if (resources == null)
            {
                var fg = Foreground; var subtle = B(0x99FFFFFF);
                var side = new Thickness(12, 0, 12, 0);
                resources = new Dictionary<string, object>
                {
                    ["PhoneFontFamilyNormal"] = new FontFamily("Segoe WP"), ["PhoneFontFamilyLight"] = new FontFamily("Segoe WP Light"),
                    ["PhoneFontFamilySemiLight"] = new FontFamily("Segoe WP SemiLight"), ["PhoneFontFamilySemiBold"] = new FontFamily("Segoe WP Semibold"),
                    ["PhoneFontSizeSmall"] = 18.667, ["PhoneFontSizeNormal"] = 20.0, ["PhoneFontSizeMedium"] = 22.667, ["PhoneFontSizeMediumLarge"] = 25.333,
                    ["PhoneFontSizeLarge"] = 32.0, ["PhoneFontSizeExtraLarge"] = 42.667, ["PhoneFontSizeExtraExtraLarge"] = 72.0, ["PhoneFontSizeHuge"] = 186.667,
                    ["PhoneForegroundBrush"] = fg, ["PhoneBackgroundBrush"] = B(0xFF000000), ["PhoneContrastForegroundBrush"] = B(0xFF000000),
                    ["PhoneContrastBackgroundBrush"] = B(0xFFFFFFFF), ["PhoneAccentBrush"] = Accent, ["PhoneChromeBrush"] = B(0xFF1F1F1F),
                    ["PhoneSubtleBrush"] = subtle, ["PhoneDisabledBrush"] = B(0x66FFFFFF), ["PhoneTextBoxBrush"] = B(0xBFFFFFFF),
                    ["PhoneTextBoxForegroundBrush"] = B(0xFF000000), ["PhoneTextBoxEditBackgroundBrush"] = B(0xFFFFFFFF), ["PhoneTextBoxEditBorderBrush"] = B(0xFFFFFFFF),
                    ["PhoneTextBoxReadOnlyBrush"] = B(0x77000000), ["PhoneBorderBrush"] = B(0xBFFFFFFF), ["PhoneSemitransparentBrush"] = B(0xAA000000),
                    ["PhoneInactiveBrush"] = B(0x33FFFFFF), ["PhoneTransparentBrush"] = B(0x00FFFFFF), ["PhoneTextCaretBrush"] = B(0xFF000000),
                    ["PhoneTextBoxSelectionForegroundBrush"] = B(0xFFFFFFFF), ["PhoneRadioCheckBoxBrush"] = B(0xBFFFFFFF), ["PhoneRadioCheckBoxCheckBrush"] = B(0xFF000000),
                    ["PhoneProgressBarBackgroundBrush"] = B(0x19FFFFFF), ["PhoneTextHighContrastBrush"] = fg, ["PhoneTextMidContrastBrush"] = subtle, ["PhoneTextLowContrastBrush"] = B(0x73FFFFFF),
                    ["PhoneForegroundColor"] = Colors.White, ["PhoneBackgroundColor"] = Colors.Black, ["PhoneAccentColor"] = Color.FromArgb(0xFF, 0x1B, 0xA1, 0xE2),
                    ["PhoneContrastBackgroundColor"] = Colors.White, ["PhoneChromeColor"] = Color.FromArgb(0xFF, 0x1F, 0x1F, 0x1F), ["PhoneSubtleColor"] = Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF),
                    ["PhoneDisabledColor"] = Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF), ["PhoneSemitransparentColor"] = Color.FromArgb(0xAA, 0, 0, 0),
                    ["PhoneHorizontalMargin"] = side, ["PhoneVerticalMargin"] = new Thickness(0, 12, 0, 12), ["PhoneMargin"] = new Thickness(12),
                    ["PhoneTouchTargetOverhang"] = new Thickness(12), ["PhoneTouchTargetLargeOverhang"] = new Thickness(12, 20, 12, 20),
                    ["PhoneBorderThickness"] = new Thickness(3), ["PhoneStrokeThickness"] = 3.0,
                    ["PhoneTextNormalStyle"] = TextStyle("Segoe WP", 20, fg, side),
                    ["PhoneTextTitle1Style"] = TextStyle("Segoe WP SemiLight", 72, fg, new Thickness(9, 0, 12, 0)),
                    ["PhoneTextTitle2Style"] = TextStyle("Segoe WP SemiLight", 32, fg, new Thickness(10, 0, 12, 0)),
                    ["PhoneTextTitle3Style"] = TextStyle("Segoe WP SemiLight", 22.667, fg, side),
                    ["PhoneTextLargeStyle"] = TextStyle("Segoe WP SemiLight", 32, fg, side),
                    ["PhoneTextExtraLargeStyle"] = TextStyle("Segoe WP SemiLight", 42.667, fg, side),
                    ["PhoneTextGroupHeaderStyle"] = TextStyle("Segoe WP SemiLight", 32, subtle, side),
                    ["PhoneTextSubtleStyle"] = TextStyle("Segoe WP", 20, subtle, side),
                    ["PhoneTextSmallStyle"] = TextStyle("Segoe WP", 18.667, subtle, side),
                    ["PhoneTextContrastStyle"] = TextStyle("Segoe WP Semibold", 20, B(0xFF000000), side),
                    ["PhoneTextAccentStyle"] = TextStyle("Segoe WP Semibold", 20, Accent, side),
                    ["PhoneTextHugeStyle"] = TextStyle("Segoe WP Light", 186.667, fg, side),
                };
            }
            return resources.TryGetValue(k, out var v) ? v : null;
        }
    }
}
