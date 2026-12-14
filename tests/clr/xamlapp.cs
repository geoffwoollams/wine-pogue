// IL-only XAML test app: what a Windows 8.1 / pre-.NET Native C# XAML app does through the CLR's WinRT interop.
// An App derived from Application (WinRT composition: the CLR object is the outer object, OnLaunched an override
// called from native XAML), a Page subclass, a Button Click handler, a binding to a managed view model
// (INotifyPropertyChanged and ICustomPropertyProvider made by the CLR), a DispatcherTimer, Window.Current and the back
// key (SystemNavigationManager.BackRequested, from the keyboard's browser back key).
// Built by tests/clr/build.sh, run by tests/clr/run.sh; prints one line per check, exit status 0 when all passed.
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Media;

[assembly: TargetFramework(".NETCore,Version=v4.5.1", FrameworkDisplayName = ".NET for Windows Store apps (Windows 8.1)")]

class ViewModel : INotifyPropertyChanged
{
    string message = "first";
    public event PropertyChangedEventHandler PropertyChanged;
    public string Message
    {
        get => message;
        set { message = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Message))); }
    }
}

class MainPage : Page
{
    public readonly TextBlock Bound = new TextBlock();
    public readonly Button Button = new Button { Content = "Click me" };
    public readonly ViewModel Model = new ViewModel();
    public bool Loaded_, Clicked;

    public MainPage()
    {
        var panel = new StackPanel { Background = new SolidColorBrush(Windows.UI.Colors.DarkSlateBlue) };
        panel.Children.Add(new TextBlock { Text = "Hello from .NET on wine-pogue", FontSize = 32 });
        panel.Children.Add(Bound);
        panel.Children.Add(Button);
        Content = panel;
        DataContext = Model;
        Bound.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath("Message") });
        Button.Click += (s, e) => Clicked = true;
        Loaded += (s, e) => Loaded_ = true;
    }
}

class App : Application
{
    static int failed;
    MainPage page;
    int ticks;
    bool backRequested;

    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
    struct RECT { public int left, top, right, bottom; }

    // the touch contacts the page saw: each finger's first and last place
    System.Collections.Generic.Dictionary<uint, Windows.Foundation.Point> touchFirst = new System.Collections.Generic.Dictionary<uint, Windows.Foundation.Point>(),
        touchLast = new System.Collections.Generic.Dictionary<uint, Windows.Foundation.Point>();

    static double Distance(System.Collections.Generic.Dictionary<uint, Windows.Foundation.Point> d)
    {
        var p = new System.Collections.Generic.List<Windows.Foundation.Point>(d.Values);
        return p.Count == 2 ? Math.Sqrt((p[0].X - p[1].X) * (p[0].X - p[1].X) + (p[0].Y - p[1].Y) * (p[0].Y - p[1].Y)) : 0;
    }

    void Wheel(int delta)
    {
        GetWindowRect(GetActiveWindow(), out var r);
        SetCursorPos((r.left + r.right) / 2, (r.top + r.bottom) / 2);
        touchFirst.Clear(); touchLast.Clear();
        mouse_event(0x0800 /* MOUSEEVENTF_WHEEL */, 0, 0, delta, UIntPtr.Zero);
    }

    void PinchCheck(string name, bool spread)
    {
        double first = Distance(touchFirst), last = Distance(touchLast);
        Console.WriteLine("  fingers " + touchFirst.Count + ", " + first.ToString("0") + " -> " + last.ToString("0") + " apart");
        Check(name, touchFirst.Count == 2 && last > 0 && (spread ? last > first * 1.2 : last < first / 1.2));
    }

    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + name);
        if (!ok) failed++;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Check("OnLaunched override", true);
        page = new MainPage();
        Window.Current.Content = page;
        Window.Current.Activate();
        Check("Window.Current.Content is the page", ReferenceEquals(Window.Current.Content, page));
        Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested += (s, e) =>
        {
            backRequested = true;
            e.Handled = true;   // handled: the app stays
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (s, e) => Step(timer);
        timer.Start();
    }

    void Step(DispatcherTimer timer)
    {
        switch (++ticks)
        {
        case 1:
            Check("DispatcherTimer.Tick", true);
            Check("Page.Loaded", page.Loaded_);
            Check("binding to a managed property", page.Bound.Text == "first");
            page.Model.Message = "second";
            break;
        case 2:
            Check("INotifyPropertyChanged updates the binding", page.Bound.Text == "second");
            // what a click does: the automation peer's Invoke raises Click
            var peer = new Windows.UI.Xaml.Automation.Peers.ButtonAutomationPeer(page.Button);
            ((Windows.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(
                Windows.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
            break;
        case 3:
            Check("Button.Click handler", page.Clicked);
            Check("layout ran", page.ActualWidth > 0 && page.Button.ActualHeight > 0);
            PostMessageW(GetActiveWindow(), 0x0100 /* WM_KEYDOWN */, (IntPtr)0xa6 /* VK_BROWSER_BACK */, (IntPtr)1);
            break;
        case 4:
            Check("back key raises BackRequested", backRequested);
            if (Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1")
            {
                // a phone app that asks for no size fills the (landscape) screen, still a portrait phone; asking for
                // portrait only turns its window upright
                var display = Windows.Graphics.Display.DisplayInformation.GetForCurrentView();
                Check("phone: no launch size fills the screen (NativeOrientation portrait)", Window.Current.Bounds.Width > Window.Current.Bounds.Height &&
                      display.NativeOrientation == Windows.Graphics.Display.DisplayOrientations.Portrait);
                Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = Windows.Graphics.Display.DisplayOrientations.Portrait;
                break;
            }
            goto case 5;
        case 5:
            if (Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1")
            {
                Check("phone: AutoRotationPreferences turns it upright", Window.Current.Bounds.Height > Window.Current.Bounds.Width &&
                      Windows.Graphics.Display.DisplayInformation.GetForCurrentView().CurrentOrientation == Windows.Graphics.Display.DisplayOrientations.Portrait);
                // a phone has no wheel: one nothing uses becomes two fingers, spreading as it turns up
                Windows.UI.Xaml.Input.PointerEventHandler record = (s, e) =>
                {
                    if (e.Pointer.PointerDeviceType != Windows.Devices.Input.PointerDeviceType.Touch) return;
                    var pt = e.GetCurrentPoint(null).Position;
                    if (!touchFirst.ContainsKey(e.Pointer.PointerId)) touchFirst[e.Pointer.PointerId] = pt;
                    touchLast[e.Pointer.PointerId] = pt;
                };
                page.PointerPressed += record;
                page.PointerMoved += record;
                Wheel(240);
                break;
            }
            goto case 9;
        case 7:
            PinchCheck("phone: the wheel turned up spreads two fingers (zoom in)", true);
            Wheel(-240);
            break;
        case 9:
            if (Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1")
                PinchCheck("phone: the wheel turned down brings them together (zoom out)", false);
            // with a (virtual) controller that pulls its right trigger once pull.txt appears (build/ptools/pinchpad.py)
            if (Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1" && Environment.GetEnvironmentVariable("XAMLAPP_PAD") == "1")
            {
                touchFirst.Clear(); touchLast.Clear();
                System.IO.File.WriteAllText("pull.txt", "RT");
                break;
            }
            goto case 20;
        case 18:
            PinchCheck("phone: the right trigger spreads two fingers", true);
            goto case 20;
        case 20:
            timer.Stop();
            Console.WriteLine(failed == 0 ? "all checks passed" : failed + " check(s) FAILED");
            Environment.ExitCode = failed == 0 ? 0 : 1;
            Current.Exit();
            break;
        }
    }

    static int Main()
    {
        Console.WriteLine("runtime " + Environment.Version + ", " + (IntPtr.Size * 8) + "-bit");
        Environment.ExitCode = 2;   // stays when the app never gets as far as its checks
        Application.Start(p => new App());
        return Environment.ExitCode;
    }
}
