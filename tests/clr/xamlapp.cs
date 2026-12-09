// IL-only XAML test app: what a Windows 8.1 / pre-.NET Native C# XAML app does through the CLR's WinRT interop.
// An App derived from Application (WinRT composition: the CLR object is the outer object, OnLaunched an override
// called from native XAML), a Page subclass, a Button Click handler, a binding to a managed view model
// (INotifyPropertyChanged and ICustomPropertyProvider made by the CLR), a DispatcherTimer and Window.Current.
// Built by tests/clr/build.sh, run by tests/clr/run.sh; prints one line per check, exit status 0 when all passed.
using System;
using System.ComponentModel;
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
