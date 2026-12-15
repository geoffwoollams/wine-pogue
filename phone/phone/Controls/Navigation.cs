// The phone's page navigation: PhoneApplicationFrame shows one PhoneApplicationPage at a time, made from the
// page's XAML ("/GamePage.xaml?x=1" names the resource whose x:Class is the page), with a back stack the back key walks.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using Microsoft.Phone.Controls;
using WinePogue.Phone;

namespace System.Windows.Controls
{
    public partial class Frame : ContentControl, INavigate
    {
        internal readonly List<(Uri uri, Page page)> back = new List<(Uri, Page)>();
        internal NavigationService service;
        Uri current;
        bool busy;

        internal Frame() { service = new NavigationService(this); }

        public void StopLoading() { }
        public void GoBack()
        {
            if (back.Count == 0) throw new InvalidOperationException("there is no page to go back to");
            var (uri, page) = back[back.Count - 1];
            Go(uri, NavigationMode.Back, page);
        }
        public void GoForward() => throw new InvalidOperationException("the phone has no forward navigation");
        public bool Navigate(Uri source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            Go(source, NavigationMode.New, null);
            return true;
        }
        public override void OnApplyTemplate() { }
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;

        internal Page CurrentPage => Content as Page;
        internal Uri Current => current;

        /* navigation happens after the caller returns, as on the phone */
        void Go(Uri uri, NavigationMode mode, Page cached)
        {
            System.Windows.Threading.Dispatcher.Main.BeginInvoke(() =>
            {
                if (busy) { System.Windows.Threading.Dispatcher.Main.BeginInvoke(() => Go(uri, mode, cached)); return; }
                busy = true;
                try { Navigate(uri, mode, cached); }
                finally { busy = false; }
            });
        }

        void Navigate(Uri uri, NavigationMode mode, Page cached)
        {
            var mapped = UriMapper?.MapUri(uri) ?? uri;
            Log.Trace("navigating to " + mapped);
            var leaving = CurrentPage;
            var navigating = new NavigatingCancelEventArgs(mapped, mode);
            Events.Raise(this, "Navigating", this, navigating);
            Events.Raise(service, "Navigating", this, navigating);
            if (navigating.Cancel) return;
            leaving?.NavigatingFrom(navigating);
            if (navigating.Cancel) return;

            Page page = cached;
            if (page == null)
            {
                try { page = Pages.Make(mapped); }
                catch (Exception e)
                {
                    var ex = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                    Log.Write("page " + mapped + " could not be made: " + ex);
                    var failed = new NavigationFailedEventArgs(mapped, ex);
                    Events.Raise(this, "NavigationFailed", this, failed);
                    Events.Raise(service, "NavigationFailed", this, failed);
                    if (!failed.Handled && !Application.ReportUnhandled(ex)) throw ex;
                    return;
                }
            }
            if (mode == NavigationMode.Back) back.RemoveAt(back.Count - 1);
            else if (leaving != null && current != null) back.Add((current, leaving));
            current = mapped;
            Log.Trace("page made");
            page.Attach(this, mapped);

            var args = new NavigationEventArgs(page, mapped, mode, true);
            leaving?.NavigatedFrom(new NavigationEventArgs(page, mapped, mode, true));
            Content = page;
            Log.Trace("page shown");
            SetValue(SourceProperty, mapped);
            SetValue(CurrentSourceProperty, mapped);
            SetValue(CanGoBackProperty, back.Count > 0);
            (this as PhoneApplicationFrame)?.PageShown(page as PhoneApplicationPage);
            Events.Raise(this, "Navigated", this, args);
            Events.Raise(service, "Navigated", this, args);
            page.NavigatedTo(args);
        }

        internal JournalEntry RemoveBack()
        {
            if (back.Count == 0) throw new InvalidOperationException("the back stack is empty");
            var (uri, _) = back[back.Count - 1];
            back.RemoveAt(back.Count - 1);
            SetValue(CanGoBackProperty, back.Count > 0);
            var e = new JournalEntry(uri);
            Events.Raise(this, "JournalEntryRemoved", this, new JournalEntryRemovedEventArgs(e));
            return e;
        }
        internal IEnumerable<JournalEntry> Journal => back.AsEnumerable().Reverse().Select(b => new JournalEntry(b.uri)).ToList();
    }

    public partial class Page : UserControl
    {
        NavigationContext context = new NavigationContext(new Dictionary<string, string>());
        Frame frame;
        internal Page() { }
        public NavigationContext NavigationContext => context;
        public NavigationService NavigationService => frame?.service;
        public string Title { get; set; }
        public NavigationCacheMode NavigationCacheMode => NavigationCacheMode.Disabled;
        protected virtual void OnFragmentNavigation(FragmentNavigationEventArgs e) { }
        protected virtual void OnNavigatedTo(NavigationEventArgs e) { }
        protected virtual void OnNavigatingFrom(NavigatingCancelEventArgs e) { }
        protected virtual void OnNavigatedFrom(NavigationEventArgs e) { }

        internal void Attach(Frame f, Uri uri)
        {
            frame = f;
            var q = new Dictionary<string, string>();
            string s = uri.OriginalString;
            int i = s.IndexOf('?');
            if (i >= 0)
                foreach (var kv in s.Substring(i + 1).Split('&'))
                {
                    if (kv.Length == 0) continue;
                    int eq = kv.IndexOf('=');
                    q[Uri.UnescapeDataString(eq < 0 ? kv : kv.Substring(0, eq))] = eq < 0 ? "" : Uri.UnescapeDataString(kv.Substring(eq + 1).Replace('+', ' '));
                }
            context = new NavigationContext(q);
        }
        internal void NavigatedTo(NavigationEventArgs e) { try { OnNavigatedTo(e); } catch (Exception x) { if (!Application.ReportUnhandled(x)) throw; } }
        internal void NavigatedFrom(NavigationEventArgs e) { try { OnNavigatedFrom(e); } catch (Exception x) { if (!Application.ReportUnhandled(x)) throw; } }
        internal void NavigatingFrom(NavigatingCancelEventArgs e) { try { OnNavigatingFrom(e); } catch (Exception x) { if (!Application.ReportUnhandled(x)) throw; } }
    }
}

namespace System.Windows.Navigation
{
    public sealed partial class NavigationService
    {
        readonly Frame frame;
        internal NavigationService() { }
        internal NavigationService(Frame f) { frame = f; }
        public Uri Source { get => frame?.Current; set { if (value != null) frame?.Navigate(value); } }
        public Uri CurrentSource => frame?.Current;
        public bool CanGoForward => false;
        public bool CanGoBack => frame != null && frame.back.Count > 0;
        public IEnumerable<JournalEntry> BackStack => frame?.Journal ?? Enumerable.Empty<JournalEntry>();
        public bool Navigate(Uri source) => frame?.Navigate(source) ?? false;
        public void GoForward() => frame?.GoForward();
        public void GoBack() => frame?.GoBack();
        public void StopLoading() { }
        public JournalEntry RemoveBackEntry() => frame?.RemoveBack();
    }
    public sealed partial class NavigationContext
    {
        readonly IDictionary<string, string> query;
        internal NavigationContext() { query = new Dictionary<string, string>(); }
        internal NavigationContext(IDictionary<string, string> q) { query = q; }
        public IDictionary<string, string> QueryString => query;
    }
    public sealed partial class JournalEntry : DependencyObject
    {
        internal JournalEntry() { }
        internal JournalEntry(Uri uri) { Source = uri; }
        public Uri Source { get; set; }
    }
    public sealed partial class JournalEntryRemovedEventArgs : EventArgs
    {
        readonly JournalEntry entry;
        internal JournalEntryRemovedEventArgs(JournalEntry e) { entry = e; }
        public JournalEntry Entry => entry;
    }
    public sealed partial class NavigationFailedEventArgs : EventArgs
    {
        readonly Uri uri; readonly Exception error;
        internal NavigationFailedEventArgs(Uri uri, Exception e) { this.uri = uri; error = e; }
        public Uri Uri => uri;
        public Exception Exception => error;
        public bool Handled { get; set; }
    }
}

namespace Microsoft.Phone.Controls
{
    public partial class PhoneApplicationFrame : Frame
    {
        internal static PhoneApplicationFrame First;
        public PhoneApplicationFrame()
        {
            First ??= this;
            Screen.Back = BackKey;
            PointerInput.KeyTarget = () => CurrentPage;
        }
        public IEnumerable<JournalEntry> BackStack => Journal;
        public JournalEntry RemoveBackEntry() => RemoveBack();
        public override void OnApplyTemplate() { }
        protected override Size MeasureOverride(Size availableSize) => base.MeasureOverride(availableSize);
        protected override Size ArrangeOverride(Size finalSize) => base.ArrangeOverride(finalSize);

        /* the page's orientation is the screen's */
        internal void PageShown(PhoneApplicationPage page)
        {
            if (page == null) return;
            var want = page.SupportedOrientations;
            // a page that turns with the phone is landscape: a PC's screen is the phone held sideways
            bool landscape = want == SupportedPageOrientation.Landscape || want == SupportedPageOrientation.PortraitOrLandscape;
            var o = landscape ? PageOrientation.LandscapeLeft : PageOrientation.PortraitUp;
            Screen.SetLandscape(landscape);
            if (Orientation != o)
            {
                SetValue(OrientationProperty, o);
                Events.Raise(this, "OrientationChanged", this, new OrientationChangedEventArgs(o));
            }
            page.Shown(o);
        }

        /* the back key: the page may cancel it, else back a page, else the app ends */
        internal bool BackKey()
        {
            var e = new CancelEventArgs();
            Events.Raise(this, "BackKeyPress", this, e);
            if (e.Cancel) return true;
            if (CurrentPage is PhoneApplicationPage p) { p.Back(e); if (e.Cancel) return true; }
            if (back.Count > 0) { GoBack(); return true; }
            return false;
        }
    }

    public partial class PhoneApplicationPage : Page
    {
        readonly Dictionary<string, object> state = new Dictionary<string, object>();
        public PhoneApplicationPage() { }
        public IDictionary<string, object> State => state;
        protected virtual void OnOrientationChanged(OrientationChangedEventArgs e) => Events.Raise(this, "OrientationChanged", this, e);
        protected virtual void OnBackKeyPress(CancelEventArgs e) => Events.Raise(this, "BackKeyPress", this, e);
        protected virtual void OnRemovedFromJournal(JournalEntryRemovedEventArgs e) { }
        internal void Back(CancelEventArgs e) { try { OnBackKeyPress(e); } catch (Exception x) { if (!Application.ReportUnhandled(x)) throw; } }
        internal void Shown(PageOrientation o)
        {
            if (Orientation == o) return;
            SetValue(OrientationProperty, o);
            var e = new OrientationChangedEventArgs(o);
            Events.Raise(this, "BeginLayoutChanged", this, e);
            try { OnOrientationChanged(e); } catch (Exception x) { if (!Application.ReportUnhandled(x)) throw; }
        }
        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == SupportedOrientationsProperty && PhoneApplicationFrame.First is PhoneApplicationFrame f && f.Content == this) f.PageShown(this);
        }
    }

    public partial class OrientationChangedEventArgs : EventArgs
    {
        readonly PageOrientation o;
        public OrientationChangedEventArgs(PageOrientation orientation) { o = orientation; }
        public PageOrientation Orientation => o;
    }
    public partial class ObscuredEventArgs : EventArgs
    {
        readonly bool locked;
        public ObscuredEventArgs(bool isLocked) { locked = isLocked; }
        public bool IsLocked => locked;
    }
}

namespace WinePogue.Phone
{
    /* pages from their XAML: the resource the URI names, and the class its x:Class gives */
    public static class Pages
    {
        public static Page Make(Uri uri)
        {
            string s = uri.OriginalString;
            int q = s.IndexOf('?'); if (q >= 0) s = s.Substring(0, q);
            int h = s.IndexOf('#'); if (h >= 0) s = s.Substring(0, h);
            var (asm, path) = Resources.Component(new Uri(s, UriKind.RelativeOrAbsolute), Resources.EntryAssembly);
            using var stream = Resources.FromAssembly(asm, path) ?? throw new FileNotFoundException("no page at " + uri);
            string xaml = new StreamReader(stream).ReadToEnd();
            var m = Regex.Match(xaml, @"x:Class\s*=\s*""([^""]+)""");
            if (!m.Success) return (Page)Xaml.Load(xaml, asm);
            string cls = m.Groups[1].Value;
            var type = asm.GetType(cls) ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(cls)).FirstOrDefault(t => t != null)
                       ?? throw new TypeLoadException("no class " + cls + " for " + uri);
            Log.Write("page " + uri + ": " + type.FullName);
            return (Page)Activator.CreateInstance(type);
        }

        /* the app starts: its App class made, its services started, its first page shown */
        public static Application Start(Type appType, string firstPage)
        {
            var app = (Application)Activator.CreateInstance(appType);
            AppHost.Started(app);
            PhoneLifetime.Launching();
            var frame = PhoneApplicationFrame.First;
            if (frame == null)
            {
                // an app that makes no frame itself: one as the root
                frame = new PhoneApplicationFrame();
                if (app.RootVisual == null) app.RootVisual = frame;
            }
            frame.Navigate(new Uri(firstPage.StartsWith("/") ? firstPage : "/" + firstPage, UriKind.Relative));
            return app;
        }
    }
}
