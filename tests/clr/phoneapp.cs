// IL-only Windows Phone 8.1 test app (no UI): the Windows.Phone APIs (and the mobile-only StatusBar) from C#, as a
// Windows Phone 8.1 Store app calls them, and the Phone 8.0 ones native and Silverlight apps use. Built by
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
        Check("StatusBar", () =>
        {
            var bar = Windows.UI.ViewManagement.StatusBar.GetForCurrentView();
            bar.BackgroundOpacity = 0.5;
            bar.HideAsync().AsTask().Wait();
            return Windows.UI.ViewManagement.StatusBar.GetForCurrentView().BackgroundOpacity == 0.5 &&
                   bar.OccludedRect.Height == 0 && bar.ProgressIndicator != null;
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
