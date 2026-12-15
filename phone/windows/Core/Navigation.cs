// Navigation's event arguments (System.Windows.Navigation) and the phone's screen: its orientation and back key.
using System;
using System.Windows;

namespace System.Windows.Navigation
{
    public sealed partial class NavigationEventArgs : EventArgs
    {
        readonly object content; readonly Uri uri; readonly NavigationMode mode; readonly bool initiator;
        public NavigationEventArgs(object content, Uri uri) : this(content, uri, NavigationMode.New, true) { }
        public NavigationEventArgs(object content, Uri uri, NavigationMode navigationMode, bool isNavigationInitiator)
        { this.content = content; this.uri = uri; mode = navigationMode; initiator = isNavigationInitiator; }
        public object Content => content;
        public Uri Uri => uri;
        public NavigationMode NavigationMode => mode;
        public bool IsNavigationInitiator => initiator;
    }
    public sealed partial class NavigatingCancelEventArgs : System.ComponentModel.CancelEventArgs
    {
        readonly Uri uri; readonly NavigationMode mode; readonly bool cancelable, initiator;
        public NavigatingCancelEventArgs(Uri uri, NavigationMode mode) : this(uri, mode, true, true) { }
        public NavigatingCancelEventArgs(Uri uri, NavigationMode mode, bool isCancelable, bool isNavigationInitiator)
        { this.uri = uri; this.mode = mode; cancelable = isCancelable; initiator = isNavigationInitiator; }
        public Uri Uri => uri;
        public NavigationMode NavigationMode => mode;
        public bool IsCancelable => cancelable;
        public bool IsNavigationInitiator => initiator;
    }
}

namespace WinePogue.Phone
{
    /* the phone's screen as the pages want it, and its back key (the host's view follows these) */
    public static class Screen
    {
        public static bool Landscape { get; private set; }
        public static event Action Changed;
        public static void SetLandscape(bool landscape)
        {
            if (Landscape == landscape && Layout.Screen.Width == (landscape ? 800 : 480)) return;
            Landscape = landscape;
            Layout.Screen = landscape ? new Size(800, 480) : new Size(480, 800);
            Layout.Dirty();
            Changed?.Invoke();
        }
        /* the back key: true when the app took it (it went back a page, or cancelled); false: the app ends */
        public static Func<bool> Back;
    }
}
