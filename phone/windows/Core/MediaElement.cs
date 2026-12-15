// MediaElement: videos and sounds of a page, played by the Windows Runtime's MediaPlayer. Its states and events
// come back on the UI thread; the pictures are copied each frame by the host (WinePogue.Phone.VideoFrames.Copy) when it can.
using System;
using System.IO;
using System.Windows.Media;
using WinePogue.Phone;
using WinMedia = Windows.Media;

namespace System.Windows.Controls
{
    public sealed partial class MediaElement : FrameworkElement
    {
        WinMedia.Playback.MediaPlayer player;
        bool opened, ended;
        Bitmap frame;
        
        public MediaElement() { }

        public LicenseAcquirer LicenseAcquirer { get; set; }
        public TimelineMarkerCollection Markers { get; } = new TimelineMarkerCollection();

        public void SetSource(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            // the stream to a file of its own (the player reads files)
            string file = Path.Combine(Path.GetTempPath(), "pogue-media-" + Guid.NewGuid().ToString("N"));
            using (var f = File.Create(file)) stream.CopyTo(f);
            Open(new Uri(file));
        }
        public void SetSource(MediaStreamSource mediaStreamSource) { Log.Write("MediaElement: media stream sources are not played"); Fail("media stream sources are not supported"); }
        public void RequestLog() { }
        protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;

        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            base.OnPropertyChanged(dp, oldValue, newValue);
            if (dp == SourceProperty)
            {
                var uri = newValue as Uri;
                if (uri == null) { Close(); return; }
                if (uri.IsAbsoluteUri && (uri.Scheme == "http" || uri.Scheme == "https")) { Open(uri); return; }
                var path = WinePogue.Phone.Resources.FilePath(uri);
                if (path == null) { Fail("no file " + uri); return; }
                Open(new Uri(path));
            }
            else if (dp == VolumeProperty || dp == IsMutedProperty) Apply();
            else if (dp == PositionProperty && player != null && !quiet)
                try { player.PlaybackSession.Position = (TimeSpan)newValue; } catch { }
        }
        bool quiet;

        void Apply()
        {
            if (player == null) return;
            try { player.Volume = Math.Clamp(Volume, 0, 1); player.IsMuted = IsMuted; } catch { }
        }

        void Close()
        {
            if (player != null) { try { player.Pause(); player.Dispose(); } catch { } player = null; }
            opened = ended = false;
            frame = null;
            State(MediaElementState.Closed);
        }

        void Open(Uri file)
        {
            Close();
            State(MediaElementState.Opening);
            try
            {
                var p = new WinMedia.Playback.MediaPlayer { AutoPlay = false };
                player = p;
                try { p.IsVideoFrameServerEnabled = VideoFrames.Copy != null; } catch { }
                Apply();
                p.MediaOpened += (s, e) => Ui(() => { if (player == p) Opened(); });
                p.MediaEnded += (s, e) => Ui(() => { if (player == p) Ended(); });
                p.MediaFailed += (s, e) => Ui(() => { if (player == p) Fail(e.ErrorMessage ?? e.Error.ToString()); });
                try { p.VideoFrameAvailable += (s, e) => { if (player == p) VideoFrames.Copy?.Invoke(p, this); }; } catch { }
                p.Source = WinMedia.Core.MediaSource.CreateFromUri(file);
                Log.Write("MediaElement: " + file.LocalPath);
            }
            catch (Exception e) { Fail(e.Message); }
        }

        static void Ui(Action a) => System.Windows.Threading.Dispatcher.Main.BeginInvoke(a);

        void Opened()
        {
            opened = true;
            try
            {
                var session = player.PlaybackSession;
                quiet = true;
                SetValue(NaturalDurationProperty, new Duration(session.NaturalDuration));
                SetValue(NaturalVideoWidthProperty, (int)session.NaturalVideoWidth);
                SetValue(NaturalVideoHeightProperty, (int)session.NaturalVideoHeight);
                SetValue(CanSeekProperty, session.CanSeek);
                SetValue(CanPauseProperty, session.CanPause);
                SetValue(AudioStreamCountProperty, 1);
                quiet = false;
                Log.Write($"MediaElement: opened, {session.NaturalDuration}, {session.NaturalVideoWidth}x{session.NaturalVideoHeight}");
            }
            catch (Exception e) { quiet = false; Log.Write("MediaElement: " + e.Message); }
            InvalidateMeasure();
            Events.Raise(this, "MediaOpened", this, new RoutedEventArgs { OriginalSource = this });
            if (AutoPlay || want == MediaElementState.Playing) Play();
            else State(MediaElementState.Stopped);
        }
        MediaElementState want;

        void Ended()
        {
            ended = true;
            State(MediaElementState.Paused);
            Events.Raise(this, "MediaEnded", this, new RoutedEventArgs { OriginalSource = this });
        }

        void Fail(string why)
        {
            Log.Write("MediaElement failed: " + why);
            State(MediaElementState.Closed);
            Events.Raise(this, "MediaFailed", this, new ExceptionRoutedEventArgs(new Exception(why)) { OriginalSource = this });
        }

        void State(MediaElementState s)
        {
            if (CurrentState == s) return;
            SetValue(CurrentStateProperty, s);
            Events.Raise(this, "CurrentStateChanged", this, new RoutedEventArgs { OriginalSource = this });
        }

        public void Play()
        {
            want = MediaElementState.Playing;
            if (player == null || !opened) return;
            if (ended) { ended = false; try { player.PlaybackSession.Position = TimeSpan.Zero; } catch { } }
            try { player.Play(); } catch (Exception e) { Fail(e.Message); return; }
            State(MediaElementState.Playing);
            Tick();
        }
        public void Pause()
        {
            want = MediaElementState.Paused;
            if (player == null || !opened) return;
            try { player.Pause(); } catch { }
            State(MediaElementState.Paused);
        }
        public void Stop()
        {
            want = MediaElementState.Stopped;
            if (player == null || !opened) return;
            try { player.Pause(); player.PlaybackSession.Position = TimeSpan.Zero; } catch { }
            State(MediaElementState.Stopped);
            frame = null;
            Layout.Redraw();
        }

        /* while playing: the position, and a redraw for the next picture */
        void Tick()
        {
            if (player == null || CurrentState != MediaElementState.Playing) return;
            try { quiet = true; SetValue(PositionProperty, player.PlaybackSession.Position); } catch { } finally { quiet = false; }
            Layout.Redraw();
            Threading.Dispatcher.Main.BeginInvokeLater(Tick, 15);
        }

        /* the host's copy of the newest picture */
        internal void Frame(Bitmap b) { frame = b; Layout.Redraw(); }

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = NaturalVideoWidth, h = NaturalVideoHeight;
            if (w <= 0 || h <= 0) return new Size(0, 0);
            return Fit(new Size(w, h), availableSize);
        }
        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        Size Fit(Size natural, Size room)
        {
            if (Stretch == Stretch.None || (double.IsInfinity(room.Width) && double.IsInfinity(room.Height))) return natural;
            double sx = double.IsInfinity(room.Width) ? double.PositiveInfinity : room.Width / natural.Width;
            double sy = double.IsInfinity(room.Height) ? double.PositiveInfinity : room.Height / natural.Height;
            if (Stretch == Stretch.Uniform) { double s = Math.Min(sx, sy); return new Size(natural.Width * s, natural.Height * s); }
            if (Stretch == Stretch.UniformToFill) { double s = Math.Max(sx, sy); if (double.IsInfinity(s)) s = Math.Min(sx, sy); return new Size(natural.Width * s, natural.Height * s); }
            return new Size(double.IsInfinity(sx) ? natural.Width : room.Width, double.IsInfinity(sy) ? natural.Height : room.Height);
        }

        internal override void Render(DrawingContext dc)
        {
            var b = frame;
            if (b == null || CurrentState == MediaElementState.Stopped || CurrentState == MediaElementState.Closed) return;
            dc.Picture(b, new Rect(0, 0, ActualWidth, ActualHeight), Stretch);
        }
    }
}

namespace WinePogue.Phone
{
    /* the host copies a video's pictures (it has the graphics device the player needs for them) */
    public static class VideoFrames
    {
        public static Action<object, System.Windows.Controls.MediaElement> Copy;   // (the Windows.Media.Playback.MediaPlayer, its element)
        public static void Deliver(System.Windows.Controls.MediaElement e, Bitmap b) => System.Windows.Threading.Dispatcher.Main.BeginInvoke(() => e.Frame(b));
    }
}
