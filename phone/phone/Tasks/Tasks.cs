// The phone's launchers that leave the game for another app. On a PC: a web page opens in the browser and an e-mail in
// the mail program; the Store's pages are not opened (the game already runs as the full version, and wine-pogue never
// talks to Microsoft's Store); a call, a text message or a share has nothing to go to.
using System;
using WinePogue.Phone;

namespace Microsoft.Phone.Marketplace
{
    public sealed partial class LicenseInformation
    {
        public LicenseInformation() { }
        // the game was bought: never a trial
        public bool IsTrial() => false;
    }
}

namespace Microsoft.Phone.Tasks
{
    internal static class Launch
    {
        internal static void Uri(Uri uri)
        {
            if (uri == null) return;
            try { System.WindowsRuntimeSystemExtensions.AsTask(Windows.System.Launcher.LaunchUriAsync(uri)); }
            catch (Exception e) { Log.Write("could not open " + uri + ": " + e.Message); }
        }
    }

    public sealed partial class WebBrowserTask
    {
        public WebBrowserTask() { }
        public string URL { get => Uri?.OriginalString; set => Uri = value == null ? null : new Uri(value, UriKind.RelativeOrAbsolute); }
        public Uri Uri { get; set; }
        public void Show()
        {
            if (Uri == null) throw new InvalidOperationException("WebBrowserTask has no Uri.");
            Launch.Uri(Uri.IsAbsoluteUri ? Uri : new Uri("http://" + Uri.OriginalString));
        }
    }

    public sealed partial class EmailComposeTask
    {
        public EmailComposeTask() { }
        public string Body { get; set; }
        public string Bcc { get; set; }
        public string Cc { get; set; }
        public int? CodePage { get; set; }
        public string Subject { get; set; }
        public string To { get; set; }
        public void Show()
        {
            string q(string k, string v) => string.IsNullOrEmpty(v) ? null : k + "=" + System.Uri.EscapeDataString(v);
            var parts = new[] { q("cc", Cc), q("bcc", Bcc), q("subject", Subject), q("body", Body) };
            var query = string.Join("&", Array.FindAll(parts, p => p != null));
            Launch.Uri(new Uri("mailto:" + System.Uri.EscapeDataString(To ?? "") + (query.Length > 0 ? "?" + query : "")));
        }
    }

    public sealed partial class MarketplaceDetailTask
    {
        public MarketplaceDetailTask() { }
        public MarketplaceContentType ContentType { get; set; } = MarketplaceContentType.Applications;
        public string ContentIdentifier { get; set; }
        public void Show() => Log.Write("Store page " + (ContentIdentifier ?? "of this game") + " not opened: the Store isn't asked");
    }

    public sealed partial class MarketplaceHubTask
    {
        public MarketplaceHubTask() { }
        public MarketplaceContentType ContentType { get; set; } = MarketplaceContentType.Applications;
        public void Show() => Log.Write("Store not opened: the Store isn't asked");
    }

    public sealed partial class MarketplaceReviewTask
    {
        public MarketplaceReviewTask() { }
        public void Show() => Log.Write("Store review not opened: the Store isn't asked");
    }

    public sealed partial class MarketplaceSearchTask
    {
        public MarketplaceSearchTask() { }
        public MarketplaceContentType ContentType { get; set; } = MarketplaceContentType.Applications;
        public string SearchTerms { get; set; }
        public void Show() => Log.Write("Store search not opened: the Store isn't asked");
    }

    public sealed partial class PhoneCallTask
    {
        public PhoneCallTask() { }
        public string DisplayName { get; set; }
        public string PhoneNumber { get; set; }
        public void Show() => Log.Write("no phone to call " + PhoneNumber + " with");
    }

    public sealed partial class SmsComposeTask
    {
        public SmsComposeTask() { }
        public string Body { get; set; }
        public string To { get; set; }
        public void Show() => Log.Write("no phone to text " + To + " with");
    }

    public abstract partial class ShareTaskBase
    {
        public ShareTaskBase() { }
        public void Show() => Log.Write("nothing to share to");
    }

    public sealed partial class ShareLinkTask : ShareTaskBase
    {
        public ShareLinkTask() { }
        public Uri LinkUri { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
    }

    public sealed partial class ShareStatusTask : ShareTaskBase
    {
        public ShareStatusTask() { }
        public string Status { get; set; }
    }

    // the phone's video player over the game. Not yet: the video is skipped, as if it was tapped away at once
    public partial class MediaPlayerLauncher
    {
        public MediaPlayerLauncher() { }
        public Uri Media { get; set; }
        public MediaPlaybackControls Controls { get; set; } = MediaPlaybackControls.All;
        public MediaLocationType Location { get; set; } = MediaLocationType.Data;
        public MediaPlayerOrientation Orientation { get; set; } = MediaPlayerOrientation.Landscape;
        public void Show() => Log.Write("video " + Media + " skipped: the phone's video player isn't there yet");
    }
}
