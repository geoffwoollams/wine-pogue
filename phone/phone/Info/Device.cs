// The phone this app runs on: a Lumia 920 with 1 GB of memory, so apps choose their full-quality settings.
using System;
using System.Diagnostics;
using WinePogue.Phone;

namespace Microsoft.Phone.Info
{
    public static partial class DeviceStatus
    {
        internal const long TotalMemory = 1024L * 1024 * 1024, MemoryLimit = 380L * 1024 * 1024;
        static long peak;
        public static bool IsKeyboardDeployed => false;
        public static bool IsKeyboardPresent => false;
        public static PowerSource PowerSource => PowerSource.External;
        public static long ApplicationCurrentMemoryUsage
        {
            get
            {
                // what the app's own objects take, as a phone would count it (not the whole runtime's working set)
                long used = Math.Min(GC.GetTotalMemory(false) + 40L * 1024 * 1024, MemoryLimit - 1);
                if (used > peak) peak = used;
                return used;
            }
        }
        public static long ApplicationPeakMemoryUsage { get { _ = ApplicationCurrentMemoryUsage; return peak; } }
        public static long ApplicationMemoryUsageLimit => MemoryLimit;
        public static long DeviceTotalMemory => TotalMemory;
        public static string DeviceName => "RM-821_eu_euro1_342";
        public static string DeviceFirmwareVersion => "3051.50009.1424.0003";
        public static string DeviceHardwareVersion => "1.0.0.0";
        public static string DeviceManufacturer => "NOKIA";
        public static event EventHandler KeyboardDeployedChanged { add { } remove { } }
        public static event EventHandler PowerSourceChanged { add { } remove { } }
    }

    public static partial class DeviceExtendedProperties
    {
        static byte[] uniqueId;
        static byte[] UniqueId
        {
            get
            {
                if (uniqueId != null) return uniqueId;
                // the same for this app on this computer: from the machine and user names
                using var sha = System.Security.Cryptography.SHA1.Create();
                return uniqueId = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("pogue-phone:" + Environment.MachineName + ":" + Environment.UserName));
            }
        }
        public static object GetValue(string propertyName)
        {
            if (TryGetValue(propertyName, out var v)) return v;
            throw new ArgumentOutOfRangeException(nameof(propertyName));
        }
        public static bool TryGetValue(string propertyName, out object propertyValue)
        {
            propertyValue = propertyName switch
            {
                "DeviceManufacturer" => DeviceStatus.DeviceManufacturer,
                "DeviceName" => DeviceStatus.DeviceName,
                "DeviceUniqueId" => UniqueId.Clone(),
                "DeviceFirmwareVersion" => DeviceStatus.DeviceFirmwareVersion,
                "DeviceHardwareVersion" => DeviceStatus.DeviceHardwareVersion,
                "DeviceTotalMemory" => DeviceStatus.DeviceTotalMemory,
                "ApplicationCurrentMemoryUsage" => DeviceStatus.ApplicationCurrentMemoryUsage,
                "ApplicationPeakMemoryUsage" => DeviceStatus.ApplicationPeakMemoryUsage,
                "ApplicationWorkingSetLimit" => DeviceStatus.ApplicationMemoryUsageLimit,
                "ApplicationMemoryUsageLimit" => DeviceStatus.ApplicationMemoryUsageLimit,
                "OriginalMobileOperatorName" => "Pogue",
                "PhysicalScreenResolution" => new System.Windows.Size(768, 1280),
                "RawDpiX" => 332.0,
                "RawDpiY" => 332.0,
                "IsMultiCoreProcessor" => true,
                _ => null,
            };
            if (propertyValue == null) Log.Write("DeviceExtendedProperties: no " + propertyName);
            return propertyValue != null;
        }
    }

    public static partial class UserExtendedProperties
    {
        public static object GetValue(string propertyName)
        {
            if (TryGetValue(propertyName, out var v)) return v;
            throw new ArgumentOutOfRangeException(nameof(propertyName));
        }
        /* the user's anonymous id ("ANID"/"ANID2"): the same for this user on this computer */
        public static bool TryGetValue(string propertyName, out object propertyValue)
        {
            propertyValue = null;
            if (propertyName != "ANID" && propertyName != "ANID2") return false;
            using var sha = System.Security.Cryptography.SHA256.Create();
            var h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("pogue-user:" + Environment.UserName));
            var hex = BitConverter.ToString(h, 0, 16).Replace("-", "");
            propertyValue = propertyName == "ANID" ? "A=" + hex + "&E=1a2&W=1" : Convert.ToBase64String(h);
            return true;
        }
    }
}

namespace Microsoft.Devices
{
    public static partial class Environment
    {
        public static DeviceType DeviceType => DeviceType.Device;
    }

    /* the phone's vibration: a controller's rumble */
    public partial class VibrateController
    {
        static VibrateController current;
        System.Threading.Timer timer;
        VibrateController() { }
        public static VibrateController Default => current ??= new VibrateController();
        public void Start(TimeSpan duration)
        {
            if (duration < TimeSpan.Zero || duration > TimeSpan.FromSeconds(5)) throw new ArgumentOutOfRangeException(nameof(duration));
            Rumble(0.6);
            timer?.Dispose();
            timer = new System.Threading.Timer(_ => Rumble(0), null, duration, System.Threading.Timeout.InfiniteTimeSpan);
        }
        public void Stop() { timer?.Dispose(); Rumble(0); }
        static void Rumble(double strength)
        {
            try
            {
                foreach (var pad in Windows.Gaming.Input.Gamepad.Gamepads)
                    pad.Vibration = new Windows.Gaming.Input.GamepadVibration { LeftMotor = strength, RightMotor = strength };
            }
            catch { }
        }
    }
}
