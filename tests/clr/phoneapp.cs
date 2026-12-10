// IL-only Windows Phone 8.1 test app (no UI): the Windows.Phone APIs (and the mobile-only StatusBar) from C#, as a
// Windows Phone 8.1 Store app or a Windows 10 Mobile app calls them, and the Phone 8.0 ones native and Silverlight apps
// use. Built by
// tests/clr/build.sh against the WinRT metadata players get and Wine's windows.phone.winmd, run by tests/clr/run.sh.
// Prints one line per check; exit status 0 means every check passed.
using System;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Windows.Phone.UI.Input;

// what Visual Studio writes into a Windows Phone 8.1 Store app
[assembly: TargetFramework("WindowsPhoneApp,Version=v8.1", FrameworkDisplayName = "Windows Phone 8.1")]

static class Program
{
    static int failed;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    static extern void RtlGetDeviceFamilyInfoEnum(out ulong version, out uint family, out uint form);

    static void Check(string name, Func<bool> test)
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
        if (!ok) failed++;
    }

    static void OnBack(object sender, BackPressedEventArgs e) { e.Handled = true; }
    static void OnCamera(object sender, CameraEventArgs e) { }

    static async Task<string> Gamertag()
    {
        var profile = await Windows.Phone.System.UserProfile.GameServices.Core.GameService.GetGamerProfileAsync();
        return await profile.GetPropertyAsync("GamerTag") as string;
    }

    static int Main()
    {
        Console.WriteLine("runtime " + Environment.Version + ", " + (IntPtr.Size * 8) + "-bit");

        // the back key: a handler is taken and removed again (the keys themselves need a window: xamlapp)
        Check("HardwareButtons.BackPressed", () =>
        {
            HardwareButtons.BackPressed += OnBack;
            HardwareButtons.BackPressed -= OnBack;
            return true;
        });
        // the camera button (F9 and the controllers' right trigger): handlers are taken and removed again
        Check("HardwareButtons.Camera*", () =>
        {
            HardwareButtons.CameraHalfPressed += OnCamera;
            HardwareButtons.CameraPressed += OnCamera;
            HardwareButtons.CameraReleased += OnCamera;
            HardwareButtons.CameraHalfPressed -= OnCamera;
            HardwareButtons.CameraPressed -= OnCamera;
            HardwareButtons.CameraReleased -= OnCamera;
            return true;
        });
        Check("StatusBar", () =>
        {
            var bar = Windows.UI.ViewManagement.StatusBar.GetForCurrentView();
            bar.BackgroundOpacity = 0.5;
            bar.BackgroundColor = Windows.UI.Color.FromArgb(255, 0, 120, 215);
            bar.ForegroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);
            bar.HideAsync().AsTask().Wait();
            bar.ShowAsync().AsTask().Wait();
            var indicator = bar.ProgressIndicator;
            indicator.Text = "Loading";
            indicator.ProgressValue = 0.25;
            indicator.ShowAsync().AsTask().Wait();
            indicator.HideAsync().AsTask().Wait();
            var again = Windows.UI.ViewManagement.StatusBar.GetForCurrentView();
            return again.BackgroundOpacity == 0.5 && again.BackgroundColor.Value.B == 215 &&
                   again.ForegroundColor.Value.R == 255 && bar.OccludedRect.Height == 0 &&
                   again.ProgressIndicator.Text == "Loading" && again.ProgressIndicator.ProgressValue == 0.25;
        });
        // phone apps (a Windows Phone 8.1 or a Windows.Mobile package) see a phone; anything else a PC
        Check("AnalyticsInfo.VersionInfo.DeviceFamily", () =>
        {
            string family = Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily;
            string want = Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1" ? "Windows.Mobile" : "Windows.Desktop";
            Console.WriteLine("     device family " + family);
            return family == want;
        });
        // native code asks ntdll: DEVICEFAMILYINFOENUM_MOBILE (4) with the phone form (1), or the desktop (3), on Windows 10
        Check("RtlGetDeviceFamilyInfoEnum", () =>
        {
            RtlGetDeviceFamilyInfoEnum(out ulong version, out uint family, out uint form);
            bool phone = Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1";
            Console.WriteLine("     family " + family + ", form " + form + ", version " + (version >> 48) + "." + ((version >> 32) & 0xffff));
            return family == (phone ? 4u : 3u) && (!phone || form == 1) && (version >> 48) == 10;
        });
        // and only phones have the phone's APIs: apps look for them to tell a phone from a PC
        Check("ApiInformation (phone contract)", () =>
        {
            bool phone = Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1";
            return Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent("Windows.Phone.PhoneContract", 1) == phone &&
                   Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.Phone.UI.Input.HardwareButtons") == phone &&
                   Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar") == phone &&
                   Windows.Foundation.Metadata.ApiInformation.IsEventPresent("Windows.Phone.UI.Input.HardwareButtons", "BackPressed") == phone &&
                   Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.ViewManagement.ApplicationView");
        });
        // a phone has an accelerometer: without a motion controller it is tilted with the left stick or the arrow keys
        if (Environment.GetEnvironmentVariable("WINE_UWP_PHONE") == "1")
            Check("Accelerometer tilted by the arrow keys", () =>
            {
                var acc = Windows.Devices.Sensors.Accelerometer.GetDefault();
                if (acc == null) return false;
                var rest = acc.GetCurrentReading();
                for (int i = 0; i < 40 && rest == null; i++) { System.Threading.Thread.Sleep(50); rest = acc.GetCurrentReading(); }
                if (rest == null) return false;
                keybd_event(0x27 /* VK_RIGHT */, 0, 1 /* extended */, UIntPtr.Zero);
                System.Threading.Thread.Sleep(800);
                var tilted = acc.GetCurrentReading();
                keybd_event(0x27, 0, 1 | 2 /* key up */, UIntPtr.Zero);
                Console.WriteLine("     at rest " + rest.AccelerationX.ToString("0.00") + " " + rest.AccelerationZ.ToString("0.00") +
                                  ", right " + tilted.AccelerationX.ToString("0.00") + " " + tilted.AccelerationZ.ToString("0.00"));
                return rest.AccelerationZ < -0.9 && tilted.AccelerationX > 0.5;
            });
        Check("Battery", () =>
        {
            int percent = Windows.Phone.Devices.Power.Battery.GetDefault().RemainingChargePercent;
            return percent >= 0 && percent <= 100;
        });
        Check("PowerManager", () =>
            Windows.Phone.System.Power.PowerManager.PowerSavingMode == Windows.Phone.System.Power.PowerSavingMode.Off ||
            Windows.Phone.System.Power.PowerManager.PowerSavingModeEnabled);
        Check("VibrationDevice", () =>
        {
            var device = Windows.Phone.Devices.Notification.VibrationDevice.GetDefault();
            device.Vibrate(TimeSpan.FromMilliseconds(20));
            device.Cancel();
            try { device.Vibrate(TimeSpan.FromSeconds(6)); return false; }   // over 5 s is refused, as on a phone
            catch (ArgumentException) { return true; }
        });
        Check("GameService gamer profile", () => !string.IsNullOrEmpty(Gamertag().GetAwaiter().GetResult()));
        Check("ApplicationProfile", () =>
            Windows.Phone.ApplicationModel.ApplicationProfile.Modes == Windows.Phone.ApplicationModel.ApplicationProfileModes.Default);
        Check("InstallationManager", () =>
        {
            foreach (var p in Windows.Phone.Management.Deployment.InstallationManager.FindPackagesForCurrentPublisher()) { }
            return true;
        });
        Check("RetailMode", () => !Windows.Phone.System.Profile.RetailMode.RetailModeEnabled);
        Check("StoredContact", () =>
        {
            var store = Windows.Phone.PersonalInformation.ContactStore.CreateOrOpenAsync().AsTask().Result;
            var contact = new Windows.Phone.PersonalInformation.StoredContact(store);
            contact.DisplayName = "Test";
            return contact.DisplayName == "Test";
        });
        // Windows Phone 8.0 APIs (native Direct3D and Silverlight apps): memory, the device ID, text input, speech
        Check("MemoryManager", () =>
            Windows.Phone.System.Memory.MemoryManager.ProcessCommittedBytes > 0 &&
            Windows.Phone.System.Memory.MemoryManager.ProcessCommittedLimit >= Windows.Phone.System.Memory.MemoryManager.ProcessCommittedBytes);
        Check("HostInformation", () =>
            Windows.Phone.System.Analytics.HostInformation.PublisherHostId.Length == 32 &&
            Windows.Phone.System.Analytics.HostInformation.PublisherHostId == Windows.Phone.System.Analytics.HostInformation.PublisherHostId);
        Check("KeyboardInputBuffer", () =>
        {
            var buffer = new Windows.Phone.UI.Core.KeyboardInputBuffer();
            buffer.Text = "name";
            buffer.InputScope = Windows.Phone.UI.Core.CoreInputScope.Text;
            return buffer.Text == "name" && buffer.InputScope == Windows.Phone.UI.Core.CoreInputScope.Text;
        });
        Check("SpeechSynthesizer", () =>
        {
            var synth = new Windows.Phone.Speech.Synthesis.SpeechSynthesizer();
            synth.SpeakTextAsync("hello").AsTask().Wait();
            return true;
        });
        Console.WriteLine(failed == 0 ? "all checks passed" : failed + " check(s) FAILED");
        return failed == 0 ? 0 : 1;
    }
}
