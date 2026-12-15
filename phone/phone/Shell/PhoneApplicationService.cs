// The app's lifetime on the phone: launched, deactivated when its window is hidden or suspended, activated again
// (its instance kept), closing when it ends.
using System;
using System.Collections.Generic;
using WinePogue.Phone;

namespace Microsoft.Phone.Shell
{
    public partial class PhoneApplicationService : System.Windows.IApplicationService
    {
        static PhoneApplicationService current;
        readonly Dictionary<string, object> state = new Dictionary<string, object>();
        bool started, deactivated;

        public PhoneApplicationService()
        {
            if (current == null) current = this;
        }
        public static PhoneApplicationService Current => current ??= Started(new PhoneApplicationService());
        static PhoneApplicationService Started(PhoneApplicationService s) { s.Hook(); return s; }

        public IdleDetectionMode UserIdleDetectionMode { get; set; } = IdleDetectionMode.Enabled;
        public IdleDetectionMode ApplicationIdleDetectionMode { get; set; } = IdleDetectionMode.Enabled;
        public IDictionary<string, object> State => state;
        public StartupMode StartupMode { get; private set; } = StartupMode.Launch;

        public event EventHandler<LaunchingEventArgs> Launching;
        public event EventHandler<ActivatedEventArgs> Activated;
        public event EventHandler<DeactivatedEventArgs> Deactivated;
        public event EventHandler<RunningInBackgroundEventArgs> RunningInBackground;
        public event EventHandler<ClosingEventArgs> Closing;

        public virtual void StartService(System.Windows.ApplicationServiceContext context) { current = this; Hook(); }
        public virtual void StopService() { }

        void Hook()
        {
            if (started) return;
            started = true;
            try
            {
                Windows.ApplicationModel.Core.CoreApplication.Suspending += (s, e) => RaiseDeactivated();
                Windows.ApplicationModel.Core.CoreApplication.Resuming += (s, e) => RaiseActivated();
                Windows.ApplicationModel.Core.CoreApplication.Exiting += (s, e) => RaiseClosing();
            }
            catch (Exception e) { Log.Write("PhoneApplicationService: no lifetime events: " + e.Message); }
        }

        /* the app has started (the Silverlight application or the XNA game): Launching */
        internal void RaiseLaunching()
        {
            Hook();
            try { Launching?.Invoke(this, new LaunchingEventArgs()); }
            catch (Exception e) { Log.Write("Launching: " + e); throw; }
        }
        internal void RaiseDeactivated()
        {
            if (deactivated) return;
            deactivated = true;
            Deactivated?.Invoke(this, new DeactivatedEventArgs(DeactivationReason.ApplicationAction));
        }
        internal void RaiseActivated()
        {
            if (!deactivated) return;
            deactivated = false;
            StartupMode = StartupMode.Activate;
            Activated?.Invoke(this, new ActivatedEventArgs(true));
        }
        internal void RaiseClosing() => Closing?.Invoke(this, new ClosingEventArgs());
        internal static PhoneApplicationService Existing => current;
    }

    public partial class ActivatedEventArgs : EventArgs
    {
        bool preserved;
        internal ActivatedEventArgs(bool preserved) { this.preserved = preserved; }
        public bool IsApplicationInstancePreserved => preserved;
    }
}

namespace WinePogue.Phone
{
    /* for the app host: the phone's lifetime events */
    public static class PhoneLifetime
    {
        public static void Launching() => Microsoft.Phone.Shell.PhoneApplicationService.Current.RaiseLaunching();
        public static void Closing() => Microsoft.Phone.Shell.PhoneApplicationService.Existing?.RaiseClosing();
    }
}
