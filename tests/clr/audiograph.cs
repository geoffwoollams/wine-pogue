// IL-only WinRT test app (no UI): Windows.Media.Audio.AudioGraph as C# games use it: frames in and out, a WAV file
// played through a submix, connection and node gains, looping, FileCompleted, AudioFrameCompleted, a WAV file written
// by a file output node, the device output node. Built by tests/clr/build.sh, run by tests/clr/run.sh. Prints one
// line per check; exit status 0 means every check passed.
using System;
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
            var file = Windows.Storage.StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath("media/clip.mp4")).AsTask().Result;
            var p = Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromFileAsync(file).AsTask().Result;
            Console.WriteLine($"     {p.Container?.Subtype}: video {p.Video?.Subtype} {p.Video?.Width}x{p.Video?.Height}, audio {p.Audio?.Subtype} {p.Audio?.SampleRate} Hz {p.Audio?.ChannelCount} ch");
            return p.Container.Subtype == "MPEG4" && p.Video.Subtype == "H264" && p.Video.Width == 640 && p.Video.Height == 360 &&
                   p.Audio.Subtype == "AAC" && p.Audio.SampleRate == 44100 && p.Audio.ChannelCount == 1;
        });
        Check("encoding profile from a stream", () =>
        {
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

        Console.WriteLine(failed == 0 ? "all checks passed" : failed + " check(s) FAILED");
        return failed == 0 ? 0 : 1;
    }
}
