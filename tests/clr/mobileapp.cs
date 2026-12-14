// IL-only Windows 10 Mobile test app with a window: what a Windows 10 Mobile C# XAML app does on a phone. It colours
// the status bar and shows its progress indicator, takes the hardware back button (Esc on a PC, B on a controller) and
// the camera button (F9, the right trigger), looks for the Mobile Extension SDK's contracts and types the way apps
// tell a phone from a PC, and uses the phone's own APIs (battery, vibration, the accelerometer, the visible bounds
// under the status bar, full-screen mode, the phone's orientation).
// Built by tests/clr/build.sh; packaged by tests/clr/packagemobile10 (an x86 package for the Windows.Mobile device
// family only), set up and started by tests/clr/run.sh (scripts/test-run.sh) and tests/clr/pogue-mobile.sh
// (through Pogue). Prints one line per check; "all checks passed" and exit status 0 when every check passed.
using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.ApplicationModel.Activation;
using Windows.Foundation.Metadata;
using Windows.Phone.UI.Input;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

// what Visual Studio writes into a Windows 10 UWP app built without .NET Native
[assembly: TargetFramework(".NETCore,Version=v5.0", FrameworkDisplayName = ".NET for Windows Universal")]

class App : Application
{
    static int failed;
    readonly StackPanel log = new StackPanel();
    DispatcherTimer timer;
    int ticks, backPressed, cameraPressed;

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

    void Check(string name, Func<bool> test)
    {
        bool ok;
        string detail = "";
        try { ok = test(); }
        catch (Exception e)
        {
            ok = false;
            detail = Environment.GetEnvironmentVariable("CLRTEST_VERBOSE") != null ? "\n" + e : " (" + e.GetType().Name + ": " + e.Message + ")";
        }
        Console.WriteLine((ok ? "ok   " : "FAIL ") + name + detail);
        log.Children.Add(new TextBlock { Text = (ok ? "✓ " : "✗ ") + name, FontSize = 15,
                                         Foreground = new SolidColorBrush(ok ? Colors.White : Colors.OrangeRed) });
        if (!ok) failed++;
    }

    static void Info(string text) => Console.WriteLine("     " + text);

    static void Key(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 2 /* KEYEVENTF_KEYUP */, UIntPtr.Zero);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var root = new StackPanel { Background = new SolidColorBrush(Color.FromArgb(255, 0, 60, 110)) };
        root.Children.Add(new TextBlock { Text = "WINE-POGUE", FontSize = 14, Margin = new Thickness(12, 8, 0, 0) });
        root.Children.Add(new TextBlock { Text = "phone test", FontSize = 40, Margin = new Thickness(12, 0, 0, 8) });
        log.Margin = new Thickness(12, 0, 0, 0);
        root.Children.Add(log);
        Window.Current.Content = root;
        Window.Current.Activate();

        HardwareButtons.BackPressed += (s, e) => { backPressed++; e.Handled = true; };   // handled: the app stays
        HardwareButtons.CameraPressed += (s, e) => cameraPressed++;

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (s, e) => Step();
        timer.Start();
    }

    void Step()
    {
        switch (++ticks)
        {
        case 1:
            Check("a Windows 10 Mobile device (AnalyticsInfo)", () =>
            {
                Info("device family " + Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily);
                return Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily == "Windows.Mobile";
            });
            Check("AnalyticsInfo.DeviceForm and GetSystemPropertiesAsync", () =>
            {
                var props = Windows.System.Profile.AnalyticsInfo.GetSystemPropertiesAsync(new[]
                    { "DeviceFamily", "DeviceForm", "OSVersionFull", "FlightRing", "App", "AppVer", "NoSuchThing" }).AsTask().Result;
                foreach (var p in props) Info(p.Key + " = " + p.Value);
                return Windows.System.Profile.AnalyticsInfo.DeviceForm == "Mobile" && props["DeviceFamily"] == "Windows.Mobile" &&
                       props["OSVersionFull"].Split('.').Length == 4 && props["FlightRing"] == "Retail" &&
                       props["App"] == "WinePogue.ClrTestMobile10" && !props.ContainsKey("NoSuchThing");
            });
            Check("SystemIdentification: a stable 32-byte ID for the publisher", () =>
            {
                var a = Windows.System.Profile.SystemIdentification.GetSystemIdForPublisher();
                var b = Windows.System.Profile.SystemIdentification.GetSystemIdForPublisher();
                string hex(Windows.Storage.Streams.IBuffer buf) =>
                    BitConverter.ToString(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(buf));
                Info("source " + a.Source + ", id " + hex(a.Id).Substring(0, 23) + "...");
                return a.Id.Length == 32 && hex(a.Id) == hex(b.Id) && hex(a.Id) != new string('0', 2) &&
                       a.Source == Windows.System.Profile.SystemIdentificationSource.Registry;
            });
            // what apps look for to tell a phone from a PC (the Windows 10 Mobile Extension SDK)
            Check("Mobile Extension SDK contracts and types present", () =>
            {
                var wanted = new (string, bool)[]
                {
                    ("PhoneContract 1", ApiInformation.IsApiContractPresent("Windows.Phone.PhoneContract", 1)),
                    ("DualSimTileContract 1", ApiInformation.IsApiContractPresent("Windows.Phone.StartScreen.DualSimTileContract", 1)),
                    ("HardwareButtons", ApiInformation.IsTypePresent("Windows.Phone.UI.Input.HardwareButtons")),
                    ("HardwareButtons.BackPressed", ApiInformation.IsEventPresent("Windows.Phone.UI.Input.HardwareButtons", "BackPressed")),
                    ("HardwareButtons.CameraPressed", ApiInformation.IsEventPresent("Windows.Phone.UI.Input.HardwareButtons", "CameraPressed")),
                    ("StatusBar", ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar")),
                    ("StatusBar.ShowAsync", ApiInformation.IsMethodPresent("Windows.UI.ViewManagement.StatusBar", "ShowAsync")),
                    ("VibrationDevice", ApiInformation.IsTypePresent("Windows.Phone.Devices.Notification.VibrationDevice")),
                    ("UniversalApiContract 1", ApiInformation.IsApiContractPresent("Windows.Foundation.UniversalApiContract", 1)),
                    ("no PhoneContract 2", !ApiInformation.IsApiContractPresent("Windows.Phone.PhoneContract", 2)),
                };
                bool all = true;
                foreach (var (what, ok) in wanted)
                    if (!ok) { Info("missing: " + what); all = false; }
                return all;
            });
            Check("StatusBar colours and progress indicator", () =>
            {
                var bar = StatusBar.GetForCurrentView();
                bar.BackgroundColor = Color.FromArgb(255, 0, 120, 215);
                bar.BackgroundOpacity = 1;
                bar.ForegroundColor = Colors.White;
                bar.ProgressIndicator.Text = "Signing in to Xbox Live";
                bar.ProgressIndicator.ProgressValue = null;   // the moving dots
                bar.ProgressIndicator.ShowAsync().AsTask().Wait();
                var again = StatusBar.GetForCurrentView();
                return ReferenceEquals(again, bar) && again.BackgroundColor.Value.B == 215 && again.BackgroundOpacity == 1 &&
                       again.ProgressIndicator.Text == "Signing in to Xbox Live";
            });
            // no launch size: the window fills the (landscape) screen, the phone still portrait
            Check("phone window fills the screen (NativeOrientation portrait)", () =>
            {
                var b = Window.Current.Bounds;
                var display = Windows.Graphics.Display.DisplayInformation.GetForCurrentView();
                Info("window " + b.Width + "x" + b.Height + ", " + display.CurrentOrientation);
                return b.Width > b.Height && display.NativeOrientation == Windows.Graphics.Display.DisplayOrientations.Portrait;
            });
            // Windows 10 Mobile's apps are dark unless the user chose light (a PC's default is light)
            Check("dark theme by default", () =>
            {
                var back = new UISettings().GetColorValue(UIColorType.Background);
                Info("theme " + Current.RequestedTheme + ", background " + back);
                return Current.RequestedTheme == ApplicationTheme.Dark && back.R < 64 && back.G < 64 && back.B < 64;
            });
            Check("visible bounds inside the window", () =>
            {
                var v = ApplicationView.GetForCurrentView().VisibleBounds;
                var b = Window.Current.Bounds;
                Info("visible " + v.Width + "x" + v.Height + " at " + v.X + "," + v.Y);
                return v.Width > 0 && v.Height > 0 && v.Width <= b.Width && v.Height <= b.Height;
            });
            // the back button: Esc on a PC
            SetForegroundWindow(GetActiveWindow());
            Key(0x1b /* VK_ESCAPE */);
            break;
        case 2:
            Check("HardwareButtons.BackPressed (Esc), handled: the app stays", () => backPressed == 1);
            Key(0x78 /* VK_F9: the camera button */);
            break;
        case 3:
            Check("HardwareButtons.CameraPressed (F9)", () => cameraPressed >= 1);
            Check("Battery", () =>
            {
                var percent = Windows.Phone.Devices.Power.Battery.GetDefault().RemainingChargePercent;
                Info("battery " + percent + "%");
                return percent >= 0 && percent <= 100;
            });
            Check("VibrationDevice", () =>
            {
                var v = Windows.Phone.Devices.Notification.VibrationDevice.GetDefault();
                v.Vibrate(TimeSpan.FromMilliseconds(100));
                v.Cancel();
                return true;
            });
            Check("Accelerometer (the phone's tilt)", () => Windows.Devices.Sensors.Accelerometer.GetDefault() != null);
            // a VoIP app's call, and the phone call store a PC has (no cellular lines, no call history)
            Check("VoipCallCoordinator: an outgoing call becomes active", () =>
            {
                var coordinator = Windows.ApplicationModel.Calls.VoipCallCoordinator.GetDefault();
                var reserved = coordinator.ReserveCallResourcesAsync("Calls.Task").AsTask().Result;
                var call = coordinator.RequestNewOutgoingCall("ctx", "Ada", "Pogue Talk",
                                                              Windows.ApplicationModel.Calls.VoipPhoneCallMedia.Audio);
                call.NotifyCallActive();
                Info("reserved " + reserved + ", call to " + call.ContactName + ", media " + call.CallMedia +
                     ", started " + call.StartTime.Year);
                call.NotifyCallEnded();
                return reserved == Windows.ApplicationModel.Calls.VoipPhoneCallResourceReservationStatus.Success &&
                       call.ContactName == "Ada" && call.StartTime.Year >= 2020 &&
                       Windows.ApplicationModel.Calls.VoipCallCoordinator.GetDefault() == coordinator;
            });
            Check("PhoneCallManager store: no phone lines on a PC, the watcher says so", () =>
            {
                var store = Windows.ApplicationModel.Calls.PhoneCallManager.RequestStoreAsync().AsTask().Result;
                var line = store.GetDefaultLineAsync().AsTask().Result;
                var watcher = store.RequestLineWatcher();
                int found = 0, completed = 0;
                watcher.LineAdded += (s, e) => found++;
                watcher.EnumerationCompleted += (s, e) => completed++;
                watcher.Start();
                Info("default line " + line + ", " + found + " line(s), watcher " + watcher.Status);
                return line == Guid.Empty && found == 0 && completed == 1 &&
                       watcher.Status == Windows.ApplicationModel.Calls.PhoneLineWatcherStatus.EnumerationCompleted;
            });
            Check("Radio: the computer's radios (Wi-Fi, Bluetooth, ...)", () =>
            {
                var access = Windows.Devices.Radios.Radio.RequestAccessAsync().AsTask().Result;
                var radios = Windows.Devices.Radios.Radio.GetRadiosAsync().AsTask().Result;
                bool ok = access == Windows.Devices.Radios.RadioAccessStatus.Allowed &&
                          Windows.Devices.Radios.Radio.GetDeviceSelector().Length > 0;
                foreach (var radio in radios)
                {
                    // asks for the state it already has: never switches the tester's radios
                    var state = radio.State;
                    var set = state == Windows.Devices.Radios.RadioState.Disabled ? access
                              : radio.SetStateAsync(state).AsTask().Result;
                    Info(radio.Name + " (" + radio.Kind + "): " + state + ", set to the same: " + set);
                    ok &= radio.Kind != Windows.Devices.Radios.RadioKind.Other &&
                          state != Windows.Devices.Radios.RadioState.Unknown &&
                          set == Windows.Devices.Radios.RadioAccessStatus.Allowed;
                }
                Info(radios.Count + " radio(s)");
                return ok;
            });
            Check("PhoneCallHistoryStore: empty history", () =>
            {
                var history = Windows.ApplicationModel.Calls.PhoneCallHistoryManager.RequestStoreAsync(
                    Windows.ApplicationModel.Calls.PhoneCallHistoryStoreAccessType.AppEntriesReadWrite).AsTask().Result;
                return history.GetEntryReader().ReadBatchAsync().AsTask().Result.Count == 0;
            });
            Check("ApplicationView full-screen mode (hides the status bar)", () =>
            {
                var view = ApplicationView.GetForCurrentView();
                bool entered = view.TryEnterFullScreenMode();
                bool full = view.IsFullScreenMode;
                view.ExitFullScreenMode();
                Info("full screen " + entered + "/" + full + ", after exit " + view.IsFullScreenMode);
                return entered && full && !view.IsFullScreenMode;
            });
            Check("StatusBar.HideAsync / ShowAsync", () =>
            {
                var bar = StatusBar.GetForCurrentView();
                bar.HideAsync().AsTask().Wait();
                bar.ShowAsync().AsTask().Wait();
                return true;
            });
            break;
        case 4:
            // stay on screen a moment (tests/clr/pogue-mobile.sh takes a screenshot), then quit
            if (Environment.GetEnvironmentVariable("CLRTEST_LINGER") != null && ++lingered < 15) { ticks = 3; break; }
            timer.Stop();
            Console.WriteLine(failed == 0 ? "all checks passed" : failed + " check(s) FAILED");
            Environment.ExitCode = failed == 0 ? 0 : 1;
            Current.Exit();
            break;
        }
    }
    int lingered;

    static int Main()
    {
        Console.WriteLine("runtime " + Environment.Version + ", " + (IntPtr.Size * 8) + "-bit");
        Environment.ExitCode = 2;   // stays when the app never gets as far as its checks
        Application.Start(p => new App());
        return Environment.ExitCode;
    }
}
