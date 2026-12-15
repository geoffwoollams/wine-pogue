// The phone's WebBrowser control. There is no web engine behind it yet: a page given as a string, a file of the app
// or a web address "loads" (Navigating, Navigated, LoadCompleted, in that order, as on the phone) and shows nothing;
// scripts return nothing. Ad and sign-in controls built on it get their events instead of waiting for ever.
using System;
using System.Windows;
using System.Windows.Navigation;
using System.Windows.Threading;
using WinePogue.Phone;

namespace Microsoft.Phone.Controls
{
    public partial class NavigatingEventArgs : System.ComponentModel.CancelEventArgs
    {
        readonly Uri uri;
        internal NavigatingEventArgs(Uri uri) { this.uri = uri; }
        public Uri Uri => uri;
    }

    public partial class NotifyEventArgs : EventArgs
    {
        readonly string value;
        internal NotifyEventArgs(string value) { this.value = value; }
        public string Value => value;
    }

    public sealed partial class WebBrowser : WebBrowserBase, System.ComponentModel.ISupportInitialize
    {
        string page = "";
        readonly System.Collections.Generic.List<Uri> history = new System.Collections.Generic.List<Uri>();
        int at = -1;

        public WebBrowser() { }
        public override void OnApplyTemplate() { }
        void System.ComponentModel.ISupportInitialize.BeginInit() { }
        void System.ComponentModel.ISupportInitialize.EndInit() { if (Source != null) Navigate(Source); }
        protected override void OnGotFocus(RoutedEventArgs e) { }
        protected override void OnLostFocus(RoutedEventArgs e) { }

        public void Navigate(Uri uri) => Go(uri, null, true);
        public void Navigate(Uri uri, byte[] postData, string additionalHeaders) => Go(uri, null, true);
        public void NavigateToString(string html) => Go(null, html ?? "", true);
        public void GoBack() { if (at > 0) Go(history[--at], null, false); }
        public void GoForward() { if (at + 1 < history.Count) Go(history[++at], null, false); }
        public object InvokeScript(string scriptName, params string[] args) => "";
        public object InvokeScript(string scriptName) => "";
        public string SaveToString() => page;

        void Go(Uri uri, string html, bool record)
        {
            Log.Trace($"WebBrowser: {(uri != null ? uri.OriginalString : "a page of " + html.Length + " characters")}");
            Dispatcher.BeginInvoke(() =>
            {
                var navigating = new NavigatingEventArgs(uri);
                Events.Raise(this, "Navigating", this, navigating);
                if (navigating.Cancel) return;
                page = html ?? "";
                if (uri != null && record)
                {
                    if (at + 1 < history.Count) history.RemoveRange(at + 1, history.Count - at - 1);
                    history.Add(uri); at = history.Count - 1;
                }
                SetValue(CanGoBackProperty, at > 0);
                SetValue(CanGoForwardProperty, at + 1 < history.Count);
                var done = new NavigationEventArgs(null, uri);
                Events.Raise(this, "Navigated", this, done);
                Events.Raise(this, "LoadCompleted", this, done);
            });
        }
    }
}
