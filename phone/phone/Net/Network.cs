// The phone's network state: online on Wi-Fi, as games expect for their online and multiplayer parts.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Microsoft.Phone.Net.NetworkInformation
{
    public static partial class DeviceNetworkInformation
    {
        public static bool IsCellularDataRoamingEnabled => false;
        public static bool IsWiFiEnabled => true;
        public static bool IsCellularDataEnabled => true;
        public static string CellularMobileOperator => "";
        public static bool IsNetworkAvailable => true;
    }

    public sealed partial class NetworkInterface : System.Net.NetworkInformation.NetworkInterface
    {
        public static NetworkInterfaceType NetworkInterfaceType => NetworkInterfaceType.Wireless80211;
        public static NetworkInterface GetInternetInterface() => new NetworkInterface();
    }
}

namespace Microsoft.Phone.Shell
{
    public partial class LaunchingEventArgs : EventArgs { public LaunchingEventArgs() { } }
    public partial class ClosingEventArgs : EventArgs { public ClosingEventArgs() { } }
    public partial class DeactivatedEventArgs : EventArgs
    {
        readonly DeactivationReason reason;
        public DeactivatedEventArgs() { }
        public DeactivatedEventArgs(DeactivationReason reason) { this.reason = reason; }
        public DeactivationReason Reason => reason;
    }
    public partial class ActivatedEventArgs : EventArgs { public ActivatedEventArgs() { } }

    /* the app's tiles on the start screen: its own one, and the secondary ones it pins (kept for this run) */
    public sealed partial class ShellTile
    {
        static readonly List<ShellTile> tiles = new List<ShellTile> { new ShellTile(new Uri("/", UriKind.Relative)) };
        Uri uri;
        internal ShellTile() { }
        ShellTile(Uri u) { uri = u; }
        public Uri NavigationUri => uri;
        public static IEnumerable<ShellTile> ActiveTiles { get { lock (tiles) return tiles.ToList(); } }
        public static void Create(Uri navigationUri, ShellTileData initialData) => Create(navigationUri, initialData, false);
        public static void Create(Uri navigationUri, ShellTileData initialData, bool supportsWideTile)
        {
            if (navigationUri == null) throw new ArgumentNullException(nameof(navigationUri));
            lock (tiles)
            {
                if (tiles.Any(t => t.uri.OriginalString == navigationUri.OriginalString)) throw new InvalidOperationException("Tiles can only be created when the application is in the foreground");
                tiles.Add(new ShellTile(navigationUri));
            }
        }
        public void Update(ShellTileData data) { }
        public void Delete() { lock (tiles) { if (tiles.IndexOf(this) > 0) tiles.Remove(this); } }
        public static string ConvertToXMLFormat(string str) => SecurityElementEscape(str);
        static string SecurityElementEscape(string s) => s?.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
    }
}
