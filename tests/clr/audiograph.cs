// IL-only WinRT test app (no UI): Windows.Media.Audio.AudioGraph as C# games use it: frames in and out, a WAV file
// played through a submix, connection and node gains, looping, FileCompleted, AudioFrameCompleted, a WAV file written
// by a file output node, the device output node. Built by tests/clr/build.sh, run by tests/clr/run.sh. Prints one
// line per check; exit status 0 means every check passed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Render;

[assembly: TargetFramework(".NETCore,Version=v5.0", FrameworkDisplayName = ".NET for Windows Universal")]

[ComImport, Guid("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMemoryBufferByteAccess
{
    void GetBuffer(out IntPtr buffer, out uint capacity);
}

static class Program
{
    static int failed;

    static void Check(string name, Func<bool> test)
    {
        bool ok;
        string detail = "";
        var only = Environment.GetEnvironmentVariable("AG_ONLY");   // run only the checks whose name has this
        if (!string.IsNullOrEmpty(only) && !name.Contains(only)) return;
        try { ok = test(); }
        catch (Exception e)
        {
            ok = false;
            detail = Environment.GetEnvironmentVariable("CLRTEST_VERBOSE") != null ? "\n" + e : " (" + e.GetType().Name + ": " + e.Message + ")";
        }
        Console.WriteLine((ok ? "ok   " : "FAIL ") + name + detail);
        if (!ok) failed++;
    }

    static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op) => op.AsTask().GetAwaiter().GetResult();

    static AudioGraph NewGraph()
    {
        var result = Wait(AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.GameEffects)));
        if (result.Status != AudioGraphCreationStatus.Success) throw new Exception("graph: " + result.Status);
        return result.Graph;
    }

    static float[] Read(AudioFrame frame)
    {
        using (var buffer = frame.LockBuffer(AudioBufferAccessMode.Read))
        using (var reference = buffer.CreateReference())
        {
            ((IMemoryBufferByteAccess)reference).GetBuffer(out IntPtr data, out uint capacity);
            var samples = new float[buffer.Length / 4];
            Marshal.Copy(data, samples, 0, samples.Length);
            return samples;
        }
    }

    // a frame of stereo float at the graph's format: a 1 kHz sine of the given amplitude
    static AudioFrame Sine(int frames, float amplitude)
    {
        var frame = new AudioFrame((uint)(frames * 8));
        using (var buffer = frame.LockBuffer(AudioBufferAccessMode.Write))
        using (var reference = buffer.CreateReference())
        {
            ((IMemoryBufferByteAccess)reference).GetBuffer(out IntPtr data, out uint capacity);
            var samples = new float[frames * 2];
            for (int i = 0; i < frames; i++)
                samples[2 * i] = samples[2 * i + 1] = amplitude * (float)Math.Sin(2 * Math.PI * 1000 * i / 48000.0);
            Marshal.Copy(samples, 0, data, samples.Length);
            buffer.Length = (uint)(frames * 8);
        }
        return frame;
    }

    static float Peak(float[] samples)
    {
        float peak = 0;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
        return peak;
    }

    // a mono 16-bit WAV at 44.1 kHz: a 440 Hz sine at half scale
    static string WriteWav(string name, double seconds)
    {
        int frames = (int)(44100 * seconds);
        var path = Path.Combine(Environment.CurrentDirectory, name);
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + frames * 2);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(frames * 2);
            for (int i = 0; i < frames; i++) w.Write((short)(16384 * Math.Sin(2 * Math.PI * 440 * i / 44100.0)));
        }
        return path;
    }

    static int Main()
    {
        Console.WriteLine("runtime " + Environment.Version + ", " + (IntPtr.Size * 8) + "-bit");

        Check("graph format", () =>
        {
            var graph = NewGraph();
            bool ok = graph.SamplesPerQuantum == 480 && graph.EncodingProperties.SampleRate == 48000 &&
                      graph.EncodingProperties.ChannelCount == 2 && graph.EncodingProperties.Subtype == "Float";
            graph.Dispose();
            return ok;
        });

        // frames in -> frames out, with the gain of the connection and of the node, the graph's quantum events
        Check("frame input to frame output", () =>
        {
            var graph = NewGraph();
            var input = graph.CreateFrameInputNode();
            var output = graph.CreateFrameOutputNode();
            input.AddOutgoingConnection(output, 0.5);
            input.OutgoingGain = 0.5;
            int completed = 0, quanta = 0;
            input.AudioFrameCompleted += (s, e) => { if (e.Frame != null) Interlocked.Increment(ref completed); };
            graph.QuantumProcessed += (s, e) => Interlocked.Increment(ref quanta);
            input.AddFrame(Sine(4800, 0.8f));
            input.AddFrame(Sine(4800, 0.8f));
            graph.Start();
            Thread.Sleep(500);
            graph.Stop();
            var samples = Read(output.GetFrame());
            float peak = Peak(samples);
            Console.WriteLine($"     {samples.Length / 2} frames, peak {peak:F3}, {completed} frames completed, {quanta} quanta, " +
                              $"count {graph.CompletedQuantumCount}");
            bool ok = samples.Length / 2 >= 9600 && Math.Abs(peak - 0.2f) < 0.01f && completed == 2 && quanta >= 20 &&
                      graph.CompletedQuantumCount >= 20 && input.QueuedSampleCount == 0 && input.OutgoingConnections.Count == 1 &&
                      Math.Abs(input.OutgoingConnections[0].Gain - 0.5) < 1e-9;
            graph.Dispose();
            return ok;
        });

        // the frame input node asks for samples each quantum
        Check("frame input QuantumStarted", () =>
        {
            var graph = NewGraph();
            var input = graph.CreateFrameInputNode();
            var output = graph.CreateFrameOutputNode();
            input.AddOutgoingConnection(output);
            int asked = 0, required = 0;
            input.QuantumStarted += (s, e) =>
            {
                if (e.RequiredSamples > 0) { Interlocked.Increment(ref asked); required = e.RequiredSamples; s.AddFrame(Sine(e.RequiredSamples, 0.5f)); }
            };
            graph.Start();
            Thread.Sleep(300);
            graph.Stop();
            float peak = Peak(Read(output.GetFrame()));
            Console.WriteLine($"     asked {asked} times for {required} samples, peak {peak:F3}");
            graph.Dispose();
            return asked >= 10 && required == 480 && Math.Abs(peak - 0.5f) < 0.01f;
        });

        // a WAV file at 44.1 kHz through a submix, resampled to 48 kHz; FileCompleted at its end; LoopCount
        Check("file input through a submix", () =>
        {
            var graph = NewGraph();
            var file = Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(WriteWav("tone.wav", 0.25)));
            var result = Wait(graph.CreateFileInputNodeAsync(file));
            if (result.Status != AudioFileNodeCreationStatus.Success) throw new Exception("file node: " + result.Status);
            var node = result.FileInputNode;
            var submix = graph.CreateSubmixNode();
            var output = graph.CreateFrameOutputNode();
            node.AddOutgoingConnection(submix);
            submix.AddOutgoingConnection(output);
            node.LoopCount = 1;   // plays twice
            int done = 0;
            node.FileCompleted += (s, e) => Interlocked.Increment(ref done);
            Console.WriteLine($"     duration {node.Duration.TotalMilliseconds} ms, {node.EncodingProperties.SampleRate} Hz");
            graph.Start();
            Thread.Sleep(900);
            graph.Stop();
            var samples = Read(output.GetFrame());
            int loud = 0;
            for (int i = 0; i < samples.Length; i += 2) if (Math.Abs(samples[i]) > 0.05f) loud++;
            float peak = Peak(samples);
            Console.WriteLine($"     {loud} loud frames, peak {peak:F3}, completed {done}, position {node.Position.TotalMilliseconds} ms");
            graph.Dispose();
            return Math.Abs(node.Duration.TotalMilliseconds - 250) < 5 && done == 1 && Math.Abs(peak - 0.5f) < 0.02f &&
                   loud > 20000 && loud < 24500;
        });

        // Seek and EndTime on a file input node
        Check("file input seek and end time", () =>
        {
            var graph = NewGraph();
            var file = Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(WriteWav("tone2.wav", 1.0)));
            var node = Wait(graph.CreateFileInputNodeAsync(file)).FileInputNode;
            var output = graph.CreateFrameOutputNode();
            node.AddOutgoingConnection(output);
            node.Seek(TimeSpan.FromMilliseconds(500));
            node.EndTime = TimeSpan.FromMilliseconds(700);
            int done = 0;
            node.FileCompleted += (s, e) => Interlocked.Increment(ref done);
            graph.Start();
            Thread.Sleep(500);
            graph.Stop();
            var samples = Read(output.GetFrame());
            int loud = 0;
            for (int i = 0; i < samples.Length; i += 2) if (Math.Abs(samples[i]) > 0.05f) loud++;
            Console.WriteLine($"     {loud} loud frames, completed {done}, position {node.Position.TotalMilliseconds} ms, " +
                              $"end {node.EndTime}, loops {node.LoopCount}");
            graph.Dispose();
            return done == 1 && loud > 8000 && loud < 10000 && node.LoopCount == 0;
        });

        // a MediaSource (from a file) played by a MediaSourceAudioInputNode, MediaSourceCompleted at its end
        Check("media source input", () =>
        {
            var graph = NewGraph();
            var file = Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(WriteWav("tone3.wav", 0.25)));
            var source = Windows.Media.Core.MediaSource.CreateFromStorageFile(file);
            var result = Wait(graph.CreateMediaSourceAudioInputNodeAsync(source));
            if (result.Status != MediaSourceAudioInputNodeCreationStatus.Success) throw new Exception("status " + result.Status);
            var node = result.Node;
            var output = graph.CreateFrameOutputNode();
            node.AddOutgoingConnection(output);
            int done = 0;
            node.MediaSourceCompleted += (s, e) => Interlocked.Increment(ref done);
            graph.Start();
            Thread.Sleep(500);
            graph.Stop();
            float peak = Peak(Read(output.GetFrame()));
            Console.WriteLine($"     duration {node.Duration.TotalMilliseconds} ms, peak {peak:F3}, completed {done}, " +
                              $"same source {ReferenceEquals(node.MediaSource, source)}, state {source.State}");
            graph.Dispose();
            return done == 1 && Math.Abs(peak - 0.5f) < 0.02f && Math.Abs(node.Duration.TotalMilliseconds - 250) < 5;
        });

        // compressed files (FLAC, Vorbis, AAC, ALAC, AC-3, WMA, ...) when the folder "media" holds some
        var media = Path.Combine(Environment.CurrentDirectory, "media");
        if (Directory.Exists(media))
        {
            foreach (var path in Directory.GetFiles(media))
            {
                Check("file input " + Path.GetFileName(path), () =>
                {
                    var graph = NewGraph();
                    var file = Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(path));
                    var result = Wait(graph.CreateFileInputNodeAsync(file));
                    if (result.Status != AudioFileNodeCreationStatus.Success) throw new Exception("status " + result.Status);
                    var output = graph.CreateFrameOutputNode();
                    result.FileInputNode.AddOutgoingConnection(output);
                    graph.Start();
                    Thread.Sleep(400);
                    graph.Stop();
                    var samples = Read(output.GetFrame());
                    float peak = Peak(samples);
                    Console.WriteLine($"     {result.FileInputNode.EncodingProperties.SampleRate} Hz, " +
                                      $"{result.FileInputNode.Duration.TotalSeconds:F2} s, {samples.Length / 2} frames, peak {peak:F3}");
                    graph.Dispose();
                    return peak > 0.01f && samples.Length / 2 >= 9600;
                });
            }
        }

        // what a file output node is given becomes a WAV file, or AAC in an MP4 file
        foreach (var name in new[] { "out.wav", "out.m4a" })
        Check("file output node " + name, () =>
        {
            var graph = NewGraph();
            var folder = Wait(Windows.Storage.StorageFolder.GetFolderFromPathAsync(Environment.CurrentDirectory));
            var file = Wait(folder.CreateFileAsync(name, Windows.Storage.CreationCollisionOption.ReplaceExisting));
            var result = Wait(graph.CreateFileOutputNodeAsync(file));
            if (result.Status != AudioFileNodeCreationStatus.Success) throw new Exception("file output: " + result.Status);
            var input = graph.CreateFrameInputNode();
            input.AddOutgoingConnection(result.FileOutputNode);
            input.AddFrame(Sine(9600, 0.5f));
            graph.Start();
            Thread.Sleep(400);
            graph.Stop();
            var reason = Wait(result.FileOutputNode.FinalizeAsync());
            long length = new FileInfo(Path.Combine(Environment.CurrentDirectory, name)).Length;
            Console.WriteLine($"     {reason}, {length} bytes");
            graph.Dispose();
            return reason == Windows.Media.Transcoding.TranscodeFailureReason.None &&
                   length >= (name.EndsWith(".wav") ? 44 + 9600 * 4 : 2000);
        });

        Check("device output node", () =>
        {
            var graph = NewGraph();
            var result = Wait(graph.CreateDeviceOutputNodeAsync());
            var input = graph.CreateFrameInputNode();
            input.AddOutgoingConnection(result.DeviceOutputNode);
            input.AddFrame(Sine(4800, 0.0f));
            graph.Start();
            Thread.Sleep(300);
            graph.Stop();
            Console.WriteLine($"     {result.Status}, {graph.CompletedQuantumCount} quanta, latency {graph.LatencyInSamples}");
            bool ok = result.Status == AudioDeviceNodeCreationStatus.Success && graph.CompletedQuantumCount >= 15 &&
                      input.EffectDefinitions != null && input.EffectDefinitions.Count == 0;
            graph.Dispose();
            return ok;
        });

        // MediaPlayer.SetMediaSource with a MediaStreamSource (how Windows 8.1 apps played generated sound), and an
        // optional audio effect that doesn't exist
        Check("media player stream source", () =>
        {
            var props = Windows.Media.MediaProperties.AudioEncodingProperties.CreatePcm(48000, 2, 16);
            var mss = new Windows.Media.Core.MediaStreamSource(new Windows.Media.Core.AudioStreamDescriptor(props));
            mss.Duration = TimeSpan.FromSeconds(1);
            long time = 0;
            int requests = 0;
            mss.SampleRequested += (s, e) =>
            {
                Interlocked.Increment(ref requests);
                if (time >= 10000000) return;   // the end
                var buffer = new Windows.Storage.Streams.Buffer(19200) { Length = 19200 };
                e.Request.Sample = Windows.Media.Core.MediaStreamSample.CreateFromBuffer(buffer, TimeSpan.FromTicks(time));
                e.Request.Sample.Duration = TimeSpan.FromMilliseconds(100);
                time += 1000000;
            };
            var player = new Windows.Media.Playback.MediaPlayer();
            var opened = new ManualResetEventSlim();
            player.MediaOpened += (s, e) => opened.Set();
            player.AddAudioEffect("Wine.Test.NoSuchEffect", true, null);
            player.SetMediaSource(mss);
            player.Play();
            bool ok = opened.Wait(5000);
            Thread.Sleep(500);
            Console.WriteLine($"     opened {ok}, {requests} samples asked for, state {player.PlaybackSession.PlaybackState}");
            player.Dispose();
            return ok && requests > 0;
        });

        // MediaTranscoder: a video to MP4 (H.264 + AAC) at VGA, sound to M4A and WAV, trimmed, with progress
        var folder = Windows.Storage.StorageFolder.GetFolderFromPathAsync(Environment.CurrentDirectory).AsTask().Result;
        Func<string, Windows.Media.MediaProperties.MediaEncodingProfile, TimeSpan, Windows.Media.Transcoding.TranscodeFailureReason, bool> transcode =
            (output, profile, trim, expect) =>
        {
            if (!File.Exists("media/clip.mp4")) { Console.WriteLine("     no media/clip.mp4"); return true; }
            var src = Windows.Storage.StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath("media/clip.mp4")).AsTask().Result;
            var dst = folder.CreateFileAsync(output, Windows.Storage.CreationCollisionOption.ReplaceExisting).AsTask().Result;
            var transcoder = new Windows.Media.Transcoding.MediaTranscoder { TrimStartTime = trim };
            var prepared = transcoder.PrepareFileTranscodeAsync(src, dst, profile).AsTask().Result;
            Console.WriteLine($"     {output}: can transcode {prepared.CanTranscode}, reason {prepared.FailureReason}");
            if (!prepared.CanTranscode) return prepared.FailureReason == expect;
            double last = -1;
            int reports = 0;
            var op = prepared.TranscodeAsync();
            op.Progress = (a, p) => { last = p; reports++; };
            op.AsTask().Wait(120000);
            long size = new System.IO.FileInfo(output).Length;
            Console.WriteLine($"     {output}: {op.Status}, {reports} progress reports, last {last:0}, {size} bytes");
            return op.Status == Windows.Foundation.AsyncStatus.Completed && size > 1000 && last == 100;
        };
        Check("transcode to mp4", () => transcode("t.mp4",
            Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(Windows.Media.MediaProperties.VideoEncodingQuality.Vga),
            TimeSpan.Zero, 0));
        Check("transcode to m4a, trimmed", () => transcode("t.m4a",
            Windows.Media.MediaProperties.MediaEncodingProfile.CreateM4a(Windows.Media.MediaProperties.AudioEncodingQuality.Medium),
            TimeSpan.FromSeconds(1), 0));
        Check("transcode to wav", () => transcode("t.wav",
            Windows.Media.MediaProperties.MediaEncodingProfile.CreateWav(Windows.Media.MediaProperties.AudioEncodingQuality.Low),
            TimeSpan.Zero, 0));
        Check("transcode to wmv: codec not found", () => transcode("t.wmv",
            Windows.Media.MediaProperties.MediaEncodingProfile.CreateWmv(Windows.Media.MediaProperties.VideoEncodingQuality.Vga),
            TimeSpan.Zero, Windows.Media.Transcoding.TranscodeFailureReason.CodecNotFound));

        // MediaEncodingProfile from a file and a stream: the file's own formats; the track lists
        Check("encoding profile from a file", () =>
        {
            if (!File.Exists("media/clip.mp4")) { Console.WriteLine("     no media/clip.mp4"); return true; }
            var file = Windows.Storage.StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath("media/clip.mp4")).AsTask().Result;
            var p = Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromFileAsync(file).AsTask().Result;
            Console.WriteLine($"     {p.Container?.Subtype}: video {p.Video?.Subtype} {p.Video?.Width}x{p.Video?.Height}, audio {p.Audio?.Subtype} {p.Audio?.SampleRate} Hz {p.Audio?.ChannelCount} ch");
            return p.Container.Subtype == "MPEG4" && p.Video.Subtype == "H264" && p.Video.Width == 640 && p.Video.Height == 360 &&
                   p.Audio.Subtype == "AAC" && p.Audio.SampleRate == 44100 && p.Audio.ChannelCount == 1;
        });
        Check("encoding profile from a stream", () =>
        {
            if (!File.Exists("media/test.flac")) { Console.WriteLine("     no media/test.flac"); return true; }
            var file = Windows.Storage.StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath("media/test.flac")).AsTask().Result;
            var stream = file.OpenReadAsync().AsTask().Result;
            var p = Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromStreamAsync(stream).AsTask().Result;
            Console.WriteLine($"     video {p.Video?.Subtype ?? "none"}, audio {p.Audio?.Subtype} {p.Audio?.SampleRate} Hz");
            return p.Video == null && p.Audio != null && p.Audio.SampleRate > 0;
        });
        Check("encoding profile tracks", () =>
        {
            var p = Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(Windows.Media.MediaProperties.VideoEncodingQuality.Vga);
            var a = new Windows.Media.Core.AudioStreamDescriptor(Windows.Media.MediaProperties.AudioEncodingProperties.CreateAac(48000, 2, 128000));
            a.Label = "commentary";
            p.SetAudioTracks(new[] { a });
            var got = p.GetAudioTracks();
            got.Clear();   // a copy
            var again = p.GetAudioTracks();
            Console.WriteLine($"     {again.Count} audio track(s), label {(again.Count > 0 ? again[0].Label : "-")}, {p.GetVideoTracks().Count} video, {p.GetTimedMetadataTracks().Count} metadata");
            return again.Count == 1 && again[0].Label == "commentary" && p.GetVideoTracks().Count == 0;
        });

        // subtitles inside the file (MP4 timed text, Matroska SRT and ASS) are the item's TimedMetadataTracks
        foreach (var name in new[] { "subs.mp4", "subs.mkv", "subs-ass.mkv" })
            Check("embedded subtitles " + name, () =>
            {
                var path = Path.Combine(media, name);
                if (!File.Exists(path)) { Console.WriteLine("     no " + path); return true; }
                var player = new Windows.Media.Playback.MediaPlayer();
                var item = new Windows.Media.Playback.MediaPlaybackItem(Windows.Media.Core.MediaSource.CreateFromUri(new Uri(path)));
                var opened = new ManualResetEventSlim();
                player.MediaOpened += (p, e) => opened.Set();
                player.MediaFailed += (p, e) => opened.Set();
                player.Source = item;
                opened.Wait(20000);
                for (int i = 0; i < 40 && item.TimedMetadataTracks.Count == 0; i++) Thread.Sleep(50);
                if (item.TimedMetadataTracks.Count == 0) { player.Dispose(); return false; }
                var track = item.TimedMetadataTracks[0];
                var cues = track.Cues;
                var first = cues.Count > 0 ? cues[0] as Windows.Media.Core.TimedTextCue : null;
                var second = cues.Count > 1 ? cues[1] as Windows.Media.Core.TimedTextCue : null;
                string text = first != null && first.Lines.Count > 0 ? first.Lines[0].Text : "-";
                Console.WriteLine($"     {item.TimedMetadataTracks.Count} track(s), kind {track.TimedMetadataKind}, language {track.Language}, {cues.Count} cues, first {first?.StartTime.TotalSeconds:0.0}-{(first?.StartTime + first?.Duration)?.TotalSeconds:0.0} s \"{text}\"");
                player.Dispose();
                return track.TimedMetadataKind == Windows.Media.Core.TimedMetadataKind.Subtitle && track.Language == "en" &&
                       cues.Count == 2 && text == "Hello subtitle one" && Math.Abs(first.StartTime.TotalSeconds - 1) < 0.05 &&
                       Math.Abs(first.Duration.TotalSeconds - 14) < 0.05 && second != null &&
                       (name == "subs-ass.mkv" ? second.Lines.Count == 2 && second.Lines[1].Text == "subtitle line"
                                               : second.Lines.Count == 1 && second.Lines[0].Text == "Second subtitle line");
            });

        // a film-length Matroska file (long\long.mkv, if there: an hour, 600 subtitles) is read quickly
        Check("embedded subtitles, an hour", () =>
        {
            var path = Path.Combine(Environment.CurrentDirectory, "long", "long.mkv");
            if (!File.Exists(path)) { Console.WriteLine("     no " + path); return true; }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var player = new Windows.Media.Playback.MediaPlayer();
            var item = new Windows.Media.Playback.MediaPlaybackItem(Windows.Media.Core.MediaSource.CreateFromUri(new Uri(path)));
            var opened = new ManualResetEventSlim();
            player.MediaOpened += (p, e) => opened.Set();
            player.MediaFailed += (p, e) => opened.Set();
            player.Source = item;
            opened.Wait(20000);
            var at = watch.ElapsedMilliseconds;
            for (int i = 0; i < 100 && item.TimedMetadataTracks.Count == 0; i++) Thread.Sleep(50);
            int cues = item.TimedMetadataTracks.Count > 0 ? item.TimedMetadataTracks[0].Cues.Count : 0;
            Console.WriteLine($"     opened in {at} ms, {cues} cues after {watch.ElapsedMilliseconds} ms");
            player.Dispose();
            return cues == 600 && watch.ElapsedMilliseconds < 5000;
        });

        // AdaptiveMediaSource: an HLS presentation served on this machine (AG_HLS=http://127.0.0.1:port/, e.g. by
        // tests/clr/range_server.py, which answers Range requests as real servers do), read for its
        // bit rates and whether it is live, played through MediaSource.CreateFromAdaptiveMediaSource
        string hls = Environment.GetEnvironmentVariable("AG_HLS");
        Func<string, Windows.Media.Streaming.Adaptive.AdaptiveMediaSourceCreationResult> adaptive = name =>
            Windows.Media.Streaming.Adaptive.AdaptiveMediaSource.CreateFromUriAsync(new Uri(hls + name)).AsTask().Result;
        if (hls == null) Console.WriteLine("skip adaptive media source (AG_HLS not set)");
        else
        {
            Check("adaptive media source", () =>
            {
                var r = adaptive("master.m3u8");
                var s = r.MediaSource;
                Console.WriteLine($"     {r.Status}: live {s?.IsLive}, bit rates {(s == null ? "-" : string.Join(" ", s.AvailableBitrates))}, current {s?.CurrentPlaybackBitrate}");
                if (r.Status != Windows.Media.Streaming.Adaptive.AdaptiveMediaSourceCreationStatus.Success || s.IsLive ||
                    s.AvailableBitrates.Count != 2) return false;
                var player = new Windows.Media.Playback.MediaPlayer();
                var opened = new ManualResetEventSlim();
                player.MediaOpened += (p, e) => opened.Set();
                player.MediaFailed += (p, e) => { Console.WriteLine($"     failed: {e.Error} {e.ErrorMessage}"); opened.Set(); };
                player.Source = Windows.Media.Core.MediaSource.CreateFromAdaptiveMediaSource(s);
                player.Play();
                opened.Wait(20000);
                Thread.Sleep(1500);
                var session = player.PlaybackSession;
                Console.WriteLine($"     duration {session.NaturalDuration.TotalSeconds:0.0} s, {session.NaturalVideoWidth}x{session.NaturalVideoHeight}, position {session.Position.TotalSeconds:0.0} s, {session.PlaybackState}");
                bool ok = Math.Abs(session.NaturalDuration.TotalSeconds - 20) < 1 && session.Position.TotalSeconds > 0.3;
                player.Dispose();
                return ok;
            });
            Check("http progressive mp4", () =>
            {
                var player = new Windows.Media.Playback.MediaPlayer();
                var opened = new ManualResetEventSlim();
                player.MediaOpened += (p, e) => opened.Set();
                player.MediaFailed += (p, e) => { Console.WriteLine($"     failed: {e.Error} {e.ErrorMessage}"); opened.Set(); };
                player.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(hls + "clip.mp4"));
                player.Play();
                opened.Wait(20000);
                Thread.Sleep(1500);
                var session = player.PlaybackSession;
                Console.WriteLine($"     mp4 duration {session.NaturalDuration.TotalSeconds:0.0} s, position {session.Position.TotalSeconds:0.0} s");
                bool ok = Math.Abs(session.NaturalDuration.TotalSeconds - 20) < 1 && session.Position.TotalSeconds > 0.3;
                player.Dispose();
                return ok;
            });
            Check("adaptive media source, live", () =>
            {
                var r = adaptive("live.m3u8");
                Console.WriteLine($"     {r.Status}: live {r.MediaSource?.IsLive}");
                return r.Status == Windows.Media.Streaming.Adaptive.AdaptiveMediaSourceCreationStatus.Success && r.MediaSource.IsLive;
            });
            Check("adaptive media source, DASH and missing", () =>
            {
                var dash = adaptive("manifest.mpd");
                var missing = adaptive("nothing.m3u8");
                Console.WriteLine($"     DASH {dash.Status}, missing {missing.Status} {missing.ExtendedError:x8}");
                return dash.Status == Windows.Media.Streaming.Adaptive.AdaptiveMediaSourceCreationStatus.UnsupportedManifestContentType &&
                       missing.Status == Windows.Media.Streaming.Adaptive.AdaptiveMediaSourceCreationStatus.ManifestDownloadFailure &&
                       Windows.Media.Streaming.Adaptive.AdaptiveMediaSource.IsContentTypeSupported("application/x-mpegURL");
            });
        }

        // AudioStateMonitor: an app's sound is never muted or ducked by another's here
        Check("audio state monitor", () =>
        {
            var render = Windows.Media.Audio.AudioStateMonitor.CreateForRenderMonitoring(AudioRenderCategory.GameMedia);
            var capture = Windows.Media.Audio.AudioStateMonitor.CreateForCaptureMonitoring(Windows.Media.Capture.MediaCategory.Speech,
                                                                                            Windows.Media.Devices.AudioDeviceRole.Communications);
            var plain = Windows.Media.Audio.AudioStateMonitor.CreateForRenderMonitoring();
            int changes = 0;
            Windows.Foundation.TypedEventHandler<Windows.Media.Audio.AudioStateMonitor, object> handler = (m, e) => changes++;
            render.SoundLevelChanged += handler;
            render.SoundLevelChanged -= handler;
            Console.WriteLine($"     render {render.SoundLevel}, capture {capture.SoundLevel}, default {plain.SoundLevel}");
            return render.SoundLevel == SoundLevel.Full && capture.SoundLevel == SoundLevel.Full && plain.SoundLevel == SoundLevel.Full;
        });

        // FaceDetector/FaceTracker: no detection model, so no faces, but the formats, sizes and checks of Windows
        Check("face detector", () =>
        {
            var formats = Windows.Media.FaceAnalysis.FaceDetector.GetSupportedBitmapPixelFormats();
            var detector = Wait(Windows.Media.FaceAnalysis.FaceDetector.CreateAsync());
            var tracker = Wait(Windows.Media.FaceAnalysis.FaceTracker.CreateAsync());
            var gray = new Windows.Graphics.Imaging.SoftwareBitmap(Windows.Graphics.Imaging.BitmapPixelFormat.Gray8, 64, 64);
            var faces = Wait(detector.DetectFacesAsync(gray));
            bool rejected = false;
            try { Wait(detector.DetectFacesAsync(new Windows.Graphics.Imaging.SoftwareBitmap(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, 64, 64))); }
            catch (ArgumentException) { rejected = true; }
            var frame = Windows.Media.VideoFrame.CreateWithSoftwareBitmap(gray);
            var tracked = Wait(tracker.ProcessNextFrameAsync(frame));
            detector.MinDetectableFaceSize = new Windows.Graphics.Imaging.BitmapSize { Width = 60, Height = 60 };
            Console.WriteLine($"     supported {Windows.Media.FaceAnalysis.FaceDetector.IsSupported}, formats {string.Join(",", formats)}, " +
                              $"{faces.Count} faces, {tracked.Count} tracked, Bgra8 rejected {rejected}, min {detector.MinDetectableFaceSize.Width}");
            return Windows.Media.FaceAnalysis.FaceDetector.IsSupported && Windows.Media.FaceAnalysis.FaceTracker.IsSupported &&
                   formats.Count == 2 && Windows.Media.FaceAnalysis.FaceDetector.IsBitmapPixelFormatSupported(Windows.Graphics.Imaging.BitmapPixelFormat.Nv12) &&
                   !Windows.Media.FaceAnalysis.FaceTracker.IsBitmapPixelFormatSupported(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8) &&
                   faces.Count == 0 && tracked.Count == 0 && rejected && detector.MinDetectableFaceSize.Width == 60;
        });
        // MediaTimelineController: a clock that runs at ClockRate, raises its events, loops or ends at its Duration,
        // and that a MediaPlayer follows
        Check("timeline controller", () =>
        {
            var c = new Windows.Media.MediaTimelineController();
            int positions = 0, states = 0, ended = 0;
            c.PositionChanged += (s, e) => Interlocked.Increment(ref positions);
            c.StateChanged += (s, e) => Interlocked.Increment(ref states);
            c.Ended += (s, e) => Interlocked.Increment(ref ended);
            bool paused0 = c.State == Windows.Media.MediaTimelineControllerState.Paused && c.ClockRate == 1 && c.Duration == null;
            c.ClockRate = 2;
            c.Start();
            Thread.Sleep(600);
            double at = c.Position.TotalSeconds;
            c.Pause();
            double held = c.Position.TotalSeconds;
            Thread.Sleep(200);
            bool still = c.Position.TotalSeconds == held;
            c.Position = TimeSpan.FromSeconds(10);
            c.ClockRate = 1;
            c.Duration = TimeSpan.FromSeconds(10.3);
            c.Resume();
            Thread.Sleep(800);
            var endState = c.State;
            double endPos = c.Position.TotalSeconds;
            c.Position = TimeSpan.Zero;
            c.Duration = TimeSpan.FromSeconds(0.3);
            c.IsLoopingEnabled = true;
            c.Start();
            Thread.Sleep(800);
            bool looping = c.State == Windows.Media.MediaTimelineControllerState.Running && c.Position.TotalSeconds < 0.31;
            c.Pause();
            var player = new Windows.Media.Playback.MediaPlayer();
            player.TimelineController = c;
            bool same = ReferenceEquals(player.TimelineController, c);
            player.TimelineController = null;
            player.Dispose();
            Console.WriteLine($"     ran to {at:0.00} s at rate 2, held {still}, end {endState} at {endPos:0.00} s, ended {ended}, " +
                              $"looping {looping}, {positions} position and {states} state events, player follows {same}");
            return paused0 && at > 0.9 && at < 1.6 && still && endState == Windows.Media.MediaTimelineControllerState.Paused &&
                   Math.Abs(endPos - 10.3) < 0.001 && ended == 1 && looping && positions > 3 && states >= 4 && same;
        });
        Check("timeline controller drives a player", () =>
        {
            if (!File.Exists("media/clip.mp4")) { Console.WriteLine("     no media/clip.mp4"); return true; }
            var c = new Windows.Media.MediaTimelineController();
            var player = new Windows.Media.Playback.MediaPlayer { AutoPlay = false, IsMuted = true };
            var opened = new ManualResetEventSlim();
            player.MediaOpened += (p, e) => opened.Set();
            player.TimelineController = c;
            player.TimelineControllerPositionOffset = TimeSpan.FromSeconds(2);
            player.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(Path.GetFullPath("media/clip.mp4")));
            opened.Wait(10000);
            Thread.Sleep(300);
            var before = player.PlaybackSession.PlaybackState;
            c.Start();
            // the first frames of a fresh prefix can take a while: wait until the player has moved on from the offset
            for (int i = 0; i < 40 && player.PlaybackSession.Position.TotalSeconds < 2.3; i++) Thread.Sleep(100);
            var during = player.PlaybackSession.PlaybackState;
            double pos = player.PlaybackSession.Position.TotalSeconds;
            c.Pause();
            Thread.Sleep(300);
            var after = player.PlaybackSession.PlaybackState;
            c.Position = TimeSpan.FromSeconds(1);
            Thread.Sleep(500);
            double moved = player.PlaybackSession.Position.TotalSeconds;
            player.Dispose();
            Console.WriteLine($"     {before} -> {during} at {pos:0.00} s -> {after}, moved to {moved:0.00} s");
            return before == Windows.Media.Playback.MediaPlaybackState.Paused &&
                   during == Windows.Media.Playback.MediaPlaybackState.Playing && pos >= 2.3 && pos < 6 &&
                   after == Windows.Media.Playback.MediaPlaybackState.Paused && Math.Abs(moved - 3) < 0.3;
        });
        Check("play to manager", () =>
        {
            var manager = Windows.Media.PlayTo.PlayToManager.GetForCurrentView();
            Windows.Foundation.TypedEventHandler<Windows.Media.PlayTo.PlayToManager, Windows.Media.PlayTo.PlayToSourceRequestedEventArgs> handler = (m, e) => { };
            manager.SourceRequested += handler;
            manager.SourceRequested -= handler;
            bool initial = manager.DefaultSourceSelection;
            manager.DefaultSourceSelection = false;
            Windows.Media.PlayTo.PlayToManager.ShowPlayToUI();
            Console.WriteLine($"     default source selection {initial} -> {manager.DefaultSourceSelection}");
            return initial && !Windows.Media.PlayTo.PlayToManager.GetForCurrentView().DefaultSourceSelection;
        });

        // HdcpSession: the display link reports the highest protection, and asking for it succeeds
        Check("hdcp session", () =>
        {
            using (var session = new Windows.Media.Protection.HdcpSession())
            {
                var result = Wait(session.SetDesiredMinProtectionAsync(Windows.Media.Protection.HdcpProtection.On));
                var effective = session.GetEffectiveProtection();
                Windows.Foundation.TypedEventHandler<Windows.Media.Protection.HdcpSession, object> handler = (s, e) => { };
                session.ProtectionChanged += handler;
                session.ProtectionChanged -= handler;
                Console.WriteLine($"     set {result}, effective {effective}, at least On {session.IsEffectiveProtectionAtLeast(Windows.Media.Protection.HdcpProtection.On)}");
                return result == Windows.Media.Protection.HdcpSetProtectionResult.Success &&
                       effective == Windows.Media.Protection.HdcpProtection.OnWithTypeEnforcement &&
                       session.IsEffectiveProtectionAtLeast(Windows.Media.Protection.HdcpProtection.OnWithTypeEnforcement);
            }
        });

        // AppCapture: nothing records the game; the metadata writer checks what it's given
        Check("app capture", () =>
        {
            var capture = Windows.Media.Capture.AppCapture.GetForCurrentView();
            Windows.Foundation.TypedEventHandler<Windows.Media.Capture.AppCapture, object> handler = (c, e) => { };
            capture.CapturingChanged += handler;
            capture.CapturingChanged -= handler;
            Windows.Media.Capture.AppCapture.SetAllowedAsync(true).AsTask().GetAwaiter().GetResult();
            var writer = new Windows.Media.Capture.AppCaptureMetadataWriter();
            writer.AddStringEvent("map", "Harbour", Windows.Media.Capture.AppCaptureMetadataPriority.Informational);
            writer.AddInt32Event("score", 1200, Windows.Media.Capture.AppCaptureMetadataPriority.Important);
            writer.AddDoubleEvent("speed", 12.5, Windows.Media.Capture.AppCaptureMetadataPriority.Informational);
            writer.StartStringState("level", "1", Windows.Media.Capture.AppCaptureMetadataPriority.Important);
            writer.StartInt32State("lives", 3, Windows.Media.Capture.AppCaptureMetadataPriority.Informational);
            writer.StopState("level");
            writer.StopAllStates();
            bool rejected = false;
            try { writer.AddInt32Event("", 1, Windows.Media.Capture.AppCaptureMetadataPriority.Important); } catch (ArgumentException) { rejected = true; }
            ulong storage = writer.RemainingStorageBytesAvailable;
            writer.Dispose();
            Console.WriteLine($"     capturing {capture.IsCapturingAudio}/{capture.IsCapturingVideo}, storage {storage}, empty name rejected {rejected}");
            return !capture.IsCapturingAudio && !capture.IsCapturingVideo && storage > 0 && rejected;
        });

        // MediaCapture video profiles: none, so apps initialize without one
        Check("capture video profiles", () =>
        {
            bool supported = Windows.Media.Capture.MediaCapture.IsVideoProfileSupported("camera");
            var all = Windows.Media.Capture.MediaCapture.FindAllVideoProfiles("camera");
            var concurrent = Windows.Media.Capture.MediaCapture.FindConcurrentProfiles("camera");
            var known = Windows.Media.Capture.MediaCapture.FindKnownVideoProfiles("camera", Windows.Media.Capture.KnownVideoProfile.VideoRecording);
            int n = 0; foreach (var p in all) n++;
            Console.WriteLine($"     supported {supported}, {all.Count}/{concurrent.Count}/{known.Count} profiles");
            return !supported && all.Count == 0 && concurrent.Count == 0 && known.Count == 0 && n == 0;
        });

        // speech recognition: no engine, so a recognition hears nothing and ends after the initial silence timeout
        // (or StopRecognitionAsync) with no text, Rejected; the recognizer's state changes on the way
        Check("speech recognizer settings", () =>
        {
            using (var recognizer = new Windows.Media.SpeechRecognition.SpeechRecognizer())
            {
                var timeouts = recognizer.Timeouts;
                var ui = recognizer.UIOptions;
                Console.WriteLine($"     language {recognizer.CurrentLanguage.LanguageTag}, system {Windows.Media.SpeechRecognition.SpeechRecognizer.SystemSpeechLanguage.LanguageTag}, " +
                                  $"{Windows.Media.SpeechRecognition.SpeechRecognizer.SupportedTopicLanguages.Count} topic language(s), initial silence {timeouts.InitialSilenceTimeout.TotalSeconds} s");
                timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(1);
                ui.ExampleText = "say hello";
                return recognizer.Timeouts.InitialSilenceTimeout.TotalSeconds == 1 && timeouts.EndSilenceTimeout.TotalMilliseconds == 150 &&
                       ui.IsReadBackEnabled && ui.ShowConfirmation && recognizer.UIOptions.ExampleText == "say hello" &&
                       recognizer.CurrentLanguage.LanguageTag.Length > 0 &&
                       Windows.Media.SpeechRecognition.SpeechRecognizer.SupportedGrammarLanguages.Count > 0 &&
                       Wait(Windows.Media.SpeechRecognition.SpeechRecognizer.TrySetSystemSpeechLanguageAsync(recognizer.CurrentLanguage));
            }
        });
        Check("speech constraints", () =>
        {
            var list = new Windows.Media.SpeechRecognition.SpeechRecognitionListConstraint(new[] { "jump", "run" }, "moves");
            var topic = new Windows.Media.SpeechRecognition.SpeechRecognitionTopicConstraint(
                Windows.Media.SpeechRecognition.SpeechRecognitionScenario.Dictation, "notes", "dictate");
            var file = Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(WriteWav("grammar.wav", 0.1)));
            var grammar = new Windows.Media.SpeechRecognition.SpeechRecognitionGrammarFileConstraint(file);
            list.Probability = Windows.Media.SpeechRecognition.SpeechRecognitionConstraintProbability.Max;
            Console.WriteLine($"     {list.Type} {list.Tag} {list.IsEnabled} {list.Probability}, {topic.Type} {topic.Scenario} {topic.TopicHint} {topic.Tag}, {grammar.Type} {grammar.GrammarFile?.Name}");
            using (var recognizer = new Windows.Media.SpeechRecognition.SpeechRecognizer())
            {
                recognizer.Constraints.Add(list);
                recognizer.Constraints.Add(topic);
                var compiled = Wait(recognizer.CompileConstraintsAsync());
                return compiled.Status == Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success &&
                       list.Type == Windows.Media.SpeechRecognition.SpeechRecognitionConstraintType.List && list.Tag == "moves" && list.IsEnabled &&
                       topic.Type == Windows.Media.SpeechRecognition.SpeechRecognitionConstraintType.Topic && topic.TopicHint == "notes" && topic.Tag == "dictate" &&
                       grammar.Type == Windows.Media.SpeechRecognition.SpeechRecognitionConstraintType.Grammar && grammar.GrammarFile.Name == "grammar.wav" &&
                       recognizer.Constraints.Count == 2;
            }
        });
        Check("speech recognition", () =>
        {
            using (var recognizer = new Windows.Media.SpeechRecognition.SpeechRecognizer())
            {
                var states = new List<Windows.Media.SpeechRecognition.SpeechRecognizerState>();
                recognizer.StateChanged += (r, e) => { lock (states) states.Add(e.State); };
                recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(1);
                Wait(recognizer.CompileConstraintsAsync());
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var result = Wait(recognizer.RecognizeAsync());
                var took = watch.ElapsedMilliseconds;
                Console.WriteLine($"     {result.Status} \"{result.Text}\" {result.Confidence} after {took} ms, states {string.Join(",", states)}, " +
                                  $"{result.SemanticInterpretation.Properties.Count} properties, {result.GetAlternates(3).Count} alternates");
                var op = recognizer.RecognizeAsync();
                Thread.Sleep(200);
                recognizer.StopRecognitionAsync().AsTask().Wait();
                var stopped = op.AsTask().GetAwaiter().GetResult();
                Console.WriteLine($"     stopped: {stopped.Status}, state {recognizer.State}");
                return result.Status == Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success && result.Text == "" &&
                       result.Confidence == Windows.Media.SpeechRecognition.SpeechRecognitionConfidence.Rejected && took >= 900 && took < 3000 &&
                       states.Contains(Windows.Media.SpeechRecognition.SpeechRecognizerState.Capturing) &&
                       states[states.Count - 1] == Windows.Media.SpeechRecognition.SpeechRecognizerState.Idle &&
                       stopped.Status == Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.UserCanceled &&
                       recognizer.State == Windows.Media.SpeechRecognition.SpeechRecognizerState.Idle;
            }
        });

        Console.WriteLine(failed == 0 ? "all checks passed" : failed + " check(s) FAILED");
        return failed == 0 ? 0 : 1;
    }
}
