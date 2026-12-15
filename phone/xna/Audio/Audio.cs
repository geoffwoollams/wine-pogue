// XNA's sound effects on XAudio2.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using WinePogue.Phone;
using WinePogue.Phone.Native;
using static WinePogue.Phone.Native.XAudio2;

namespace Microsoft.Xna.Framework.Audio
{
    internal static unsafe class AudioEngine
    {
        static IntPtr xaudio, master;
        static bool failed;
        public static int OutputChannels = 2;
        public static readonly List<SoundEffectInstance> FireAndForget = new List<SoundEffectInstance>();
        public static readonly List<WeakReference<SoundEffectInstance>> Playing = new List<WeakReference<SoundEffectInstance>>();
        public const int MaxInstances = 64;

        public static IntPtr Master
        {
            get
            {
                if (master != IntPtr.Zero || failed) return master;
                IntPtr x, m;
                int hr = XAudio2Create(&x, 0, 1);
                if (hr < 0) { failed = true; Log.Write($"XAudio2Create failed: 0x{hr:x8}: no sound"); return IntPtr.Zero; }
                hr = CreateMasteringVoice(x, &m);
                if (hr < 0) { failed = true; Log.Write($"CreateMasteringVoice failed: 0x{hr:x8}: no sound"); return IntPtr.Zero; }
                XAUDIO2_VOICE_DETAILS d;
                GetVoiceDetails(m, &d);
                OutputChannels = (int)Math.Max(1, d.InputChannels);
                xaudio = x; master = m;
                StartEngine(x);
                FrameworkDispatcher.Updating += Update;
                return master;
            }
        }
        public static IntPtr XAudio { get { _ = Master; return xaudio; } }

        static void Update()
        {
            for (int i = FireAndForget.Count - 1; i >= 0; i--)
            {
                var s = FireAndForget[i];
                if (s.State == SoundState.Stopped) { s.Dispose(); FireAndForget.RemoveAt(i); }
            }
            DynamicSoundEffectInstance.UpdateAll();
        }

        public static int ActiveCount()
        {
            int n = 0;
            for (int i = Playing.Count - 1; i >= 0; i--)
            {
                if (!Playing[i].TryGetTarget(out var s) || s.IsDisposed || s.State == SoundState.Stopped) Playing.RemoveAt(i);
                else n++;
            }
            return n;
        }
    }

    public sealed partial class SoundEffect : IDisposable
    {
        internal readonly byte[] Format;
        internal readonly GCHandle Data;
        internal readonly int DataLength, LoopStart, LoopLength;
        static float masterVolume = 1f;

        internal SoundEffect(byte[] format, byte[] data, int loopStart, int loopLength, TimeSpan duration)
        {
            Format = format;
            Data = GCHandle.Alloc(data, GCHandleType.Pinned);
            DataLength = data.Length;
            LoopStart = loopStart; LoopLength = loopLength;
            Duration = duration;
        }
        public SoundEffect(byte[] buffer, int sampleRate, AudioChannels channels) : this(buffer, 0, buffer?.Length ?? 0, sampleRate, channels, 0, 0) { }
        public SoundEffect(byte[] buffer, int offset, int count, int sampleRate, AudioChannels channels, int loopStart, int loopLength)
            : this(Pcm(sampleRate, channels), Slice(buffer, offset, count), loopStart, loopLength, GetSampleDuration(count, sampleRate, channels)) { }

        static byte[] Slice(byte[] b, int offset, int count)
        {
            if (b == null) throw new ArgumentNullException("buffer");
            var r = new byte[count];
            Buffer.BlockCopy(b, offset, r, 0, count);
            return r;
        }
        internal static byte[] Pcm(int sampleRate, AudioChannels channels)
        {
            if (sampleRate < 8000 || sampleRate > 48000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            int ch = (int)channels;
            var f = new WAVEFORMATEX { wFormatTag = 1, nChannels = (ushort)ch, nSamplesPerSec = (uint)sampleRate, nAvgBytesPerSec = (uint)(sampleRate * ch * 2), nBlockAlign = (ushort)(ch * 2), wBitsPerSample = 16 };
            var b = new byte[18];
            MemoryMarshal.Write(b, ref f);
            return b;
        }

        public bool IsDisposed { get; private set; }
        public string Name { get; set; } = "";
        public TimeSpan Duration { get; }
        internal int Channels => BitConverter.ToUInt16(Format, 2);

        public static float MasterVolume
        {
            get => masterVolume;
            set { if (value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value)); masterVolume = value; }
        }
        public static float SpeedOfSound { get; set; } = 343.5f;
        public static float DopplerScale { get; set; } = 1f;
        public static float DistanceScale { get; set; } = 1f;

        public static SoundEffect FromStream(Stream stream)
        {
            // a RIFF WAVE file: its "fmt " and "data" chunks
            using var r = new BinaryReader(stream, System.Text.Encoding.ASCII, true);
            if (new string(r.ReadChars(4)) != "RIFF") throw new ArgumentException("Not a RIFF file.");
            r.ReadInt32();
            if (new string(r.ReadChars(4)) != "WAVE") throw new ArgumentException("Not a WAVE file.");
            byte[] fmt = null, data = null;
            while (stream.Position + 8 <= stream.Length && (fmt == null || data == null))
            {
                string id = new string(r.ReadChars(4));
                int size = r.ReadInt32();
                if (id == "fmt ") fmt = r.ReadBytes(size);
                else if (id == "data") data = r.ReadBytes(size);
                else stream.Seek(size, SeekOrigin.Current);
                if ((size & 1) != 0 && stream.Position < stream.Length) stream.ReadByte();
            }
            if (fmt == null || data == null) throw new ArgumentException("A WAVE file without fmt or data.");
            if (fmt.Length < 18) { var f = new byte[18]; Buffer.BlockCopy(fmt, 0, f, 0, fmt.Length); fmt = f; }
            int rate = BitConverter.ToInt32(fmt, 4), align = BitConverter.ToUInt16(fmt, 12);
            var dur = TimeSpan.FromSeconds(align == 0 ? 0 : (double)data.Length / align / rate);
            return new SoundEffect(fmt, data, 0, 0, dur);
        }

        public SoundEffectInstance CreateInstance() => new SoundEffectInstance(this);
        public bool Play() => Play(1f, 0f, 0f);
        public bool Play(float volume, float pitch, float pan)
        {
            if (AudioEngine.ActiveCount() >= AudioEngine.MaxInstances) return false;
            var s = new SoundEffectInstance(this) { Volume = volume, Pitch = pitch, Pan = pan };
            s.Play();
            AudioEngine.FireAndForget.Add(s);
            return true;
        }

        public static int GetSampleSizeInBytes(TimeSpan duration, int sampleRate, AudioChannels channels)
            => (int)(duration.TotalSeconds * sampleRate) * (int)channels * 2;
        public static TimeSpan GetSampleDuration(int sizeInBytes, int sampleRate, AudioChannels channels)
            => sampleRate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)sizeInBytes / ((int)channels * 2) / sampleRate);

        ~SoundEffect() { if (Data.IsAllocated) Data.Free(); }
        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            GC.SuppressFinalize(this);
            // the data stays while instances may still play it
        }
    }

    public partial class SoundEffectInstance : IDisposable
    {
        internal IntPtr Voice;
        readonly SoundEffect effect;
        float volume = 1, pitch, pan;
        bool looped, paused, started;
        internal int Channels;

        internal unsafe SoundEffectInstance(SoundEffect effect)
        {
            this.effect = effect;
            Channels = effect.Channels;
            CreateVoice(effect.Format);
        }
        internal SoundEffectInstance(byte[] format, int channels) { Channels = channels; CreateVoice(format); }

        unsafe void CreateVoice(byte[] format)
        {
            if (AudioEngine.Master == IntPtr.Zero) return;
            IntPtr v;
            fixed (byte* f = format)
            {
                int hr = CreateSourceVoice(AudioEngine.XAudio, &v, f, 0, 4f);
                if (hr < 0) { Log.Write($"CreateSourceVoice failed: 0x{hr:x8} (format {BitConverter.ToUInt16(format, 0)})"); return; }
            }
            Voice = v;
            ApplyVolume();
            ApplyPan();
        }

        ~SoundEffectInstance() { Dispose(false); }
        public bool IsDisposed { get; private set; }
        public float Volume
        {
            get => volume;
            set { if (value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value)); volume = value; ApplyVolume(); }
        }
        public float Pitch
        {
            get => pitch;
            set { if (value < -1 || value > 1) throw new ArgumentOutOfRangeException(nameof(value)); pitch = value; if (Voice != IntPtr.Zero) SetFrequencyRatio(Voice, (float)Math.Pow(2, value)); }
        }
        public float Pan
        {
            get => pan;
            set { if (value < -1 || value > 1) throw new ArgumentOutOfRangeException(nameof(value)); pan = value; ApplyPan(); }
        }
        public virtual bool IsLooped
        {
            get => looped;
            set { if (started) throw new InvalidOperationException("IsLooped cannot be changed once the instance has played."); looped = value; }
        }
        internal void ApplyVolume() { if (Voice != IntPtr.Zero) SetVolume(Voice, volume * SoundEffect.MasterVolume); }
        unsafe void ApplyPan()
        {
            if (Voice == IntPtr.Zero || AudioEngine.OutputChannels < 2) return;
            int outs = AudioEngine.OutputChannels;
            float* m = stackalloc float[Channels * outs];
            for (int i = 0; i < Channels * outs; i++) m[i] = 0;
            float l = pan <= 0 ? 1 : 1 - pan, r = pan >= 0 ? 1 : 1 + pan;
            // the matrix is output-major: m[out * channels + in]
            if (Channels == 1) { m[0] = l; m[1] = r; }
            else { m[0] = l; m[1 * Channels + 1] = r; }
            SetOutputMatrix(Voice, IntPtr.Zero, (uint)Channels, (uint)outs, m);
        }

        public virtual SoundState State
        {
            get
            {
                if (Voice == IntPtr.Zero || !started) return SoundState.Stopped;
                if (paused) return SoundState.Paused;
                return Queued() > 0 ? SoundState.Playing : SoundState.Stopped;
            }
        }
        internal unsafe int Queued()
        {
            XAUDIO2_VOICE_STATE s;
            XAudio2.GetState(Voice, &s, VOICE_NOSAMPLESPLAYED);
            return (int)s.BuffersQueued;
        }

        public virtual unsafe void Play()
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(SoundEffectInstance));
            if (Voice == IntPtr.Zero) { started = true; return; }
            if (State == SoundState.Playing) return;
            if (paused) { Resume(); return; }
            if (!started && AudioEngine.ActiveCount() >= AudioEngine.MaxInstances) throw new InstancePlayLimitException();
            if (effect != null)
            {
                FlushSourceBuffers(Voice);
                var b = new XAUDIO2_BUFFER
                {
                    Flags = END_OF_STREAM, AudioBytes = (uint)effect.DataLength, pAudioData = effect.Data.AddrOfPinnedObject(),
                };
                if (looped)
                {
                    b.LoopCount = LOOP_INFINITE;
                    b.LoopBegin = (uint)effect.LoopStart;
                    b.LoopLength = (uint)effect.LoopLength;
                }
                int hr = SubmitSourceBuffer(Voice, &b);
                if (hr < 0) Log.Write($"SubmitSourceBuffer failed: 0x{hr:x8}");
            }
            ApplyVolume();
            XAudio2.Start(Voice);
            started = true;
            paused = false;
            AudioEngine.Playing.Add(new WeakReference<SoundEffectInstance>(this));
        }
        public void Stop() => Stop(true);
        public void Stop(bool immediate)
        {
            if (Voice == IntPtr.Zero) { started = false; return; }
            if (immediate)
            {
                XAudio2.Stop(Voice);
                FlushSourceBuffers(Voice);
                started = false;
                paused = false;
            }
            else if (looped) ExitLoop(Voice);
        }
        public void Pause() { if (Voice != IntPtr.Zero && State == SoundState.Playing) { XAudio2.Stop(Voice); paused = true; } }
        public void Resume()
        {
            if (Voice == IntPtr.Zero) return;
            if (!started) { Play(); return; }
            if (paused) { XAudio2.Start(Voice); paused = false; }
        }

        public void Apply3D(AudioListener listener, AudioEmitter emitter) => Apply3D(new[] { listener }, emitter);
        public void Apply3D(AudioListener[] listeners, AudioEmitter emitter)
        {
            if (listeners == null || listeners.Length == 0 || emitter == null) return;
            // distance falls off and the side sets the pan, as a phone's stereo speaker would give it
            var l = listeners[0];
            var to = emitter.Position - l.Position;
            float dist = to.Length() / SoundEffect.DistanceScale;
            var right = Vector3.Cross(l.Forward, l.Up);
            float side = dist > 0.0001f ? Vector3.Dot(Vector3.Normalize(to), Vector3.Normalize(right)) : 0;
            Pan = MathHelper.Clamp(side, -1, 1);
            if (Voice != IntPtr.Zero) SetVolume(Voice, volume * SoundEffect.MasterVolume / Math.Max(1, dist));
        }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing)
        {
            if (IsDisposed) return;
            IsDisposed = true;
            if (Voice != IntPtr.Zero)
            {
                var v = Voice;
                Voice = IntPtr.Zero;
                XAudio2.Stop(v);
                DestroyVoice(v);
            }
        }
    }

    public sealed partial class DynamicSoundEffectInstance : SoundEffectInstance
    {
        static readonly List<WeakReference<DynamicSoundEffectInstance>> all = new List<WeakReference<DynamicSoundEffectInstance>>();
        readonly int sampleRate;
        readonly AudioChannels channels;
        readonly Queue<GCHandle> buffers = new Queue<GCHandle>();
        bool playing;

        public DynamicSoundEffectInstance(int sampleRate, AudioChannels channels) : base(SoundEffect.Pcm(sampleRate, channels), (int)channels)
        {
            this.sampleRate = sampleRate; this.channels = channels;
            lock (all) all.Add(new WeakReference<DynamicSoundEffectInstance>(this));
        }
        public override bool IsLooped { get => false; set { if (value) throw new InvalidOperationException("DynamicSoundEffectInstance cannot loop."); } }
        public int PendingBufferCount => Voice == IntPtr.Zero ? buffers.Count : Queued();
        public event EventHandler<EventArgs> BufferNeeded;

        public void SubmitBuffer(byte[] buffer) => SubmitBuffer(buffer, 0, buffer.Length);
        public unsafe void SubmitBuffer(byte[] buffer, int offset, int count)
        {
            if (buffer == null || count == 0) throw new ArgumentException("buffer");
            var copy = new byte[count];
            Buffer.BlockCopy(buffer, offset, copy, 0, count);
            var h = GCHandle.Alloc(copy, GCHandleType.Pinned);
            buffers.Enqueue(h);
            if (Voice == IntPtr.Zero) return;
            var b = new XAUDIO2_BUFFER { AudioBytes = (uint)count, pAudioData = h.AddrOfPinnedObject() };
            SubmitSourceBuffer(Voice, &b);
        }
        public TimeSpan GetSampleDuration(int sizeInBytes) => SoundEffect.GetSampleDuration(sizeInBytes, sampleRate, channels);
        public int GetSampleSizeInBytes(TimeSpan duration) => SoundEffect.GetSampleSizeInBytes(duration, sampleRate, channels);
        public override SoundState State => playing ? (base.State == SoundState.Paused ? SoundState.Paused : SoundState.Playing) : SoundState.Stopped;
        public override void Play()
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(DynamicSoundEffectInstance));
            if (Voice != IntPtr.Zero) XAudio2.Start(Voice);
            playing = true;
            Pump();
        }
        internal static void UpdateAll()
        {
            lock (all)
                for (int i = all.Count - 1; i >= 0; i--)
                {
                    if (!all[i].TryGetTarget(out var d) || d.IsDisposed) { all.RemoveAt(i); continue; }
                    d.Pump();
                }
        }
        void Pump()
        {
            if (!playing) return;
            int queued = PendingBufferCount;
            while (buffers.Count > queued) buffers.Dequeue().Free();
            // the game is asked for more while fewer than three buffers wait
            if (queued < 3) BufferNeeded?.Invoke(this, EventArgs.Empty);
        }
        protected override void Dispose(bool disposing)
        {
            playing = false;
            base.Dispose(disposing);
            while (buffers.Count > 0) buffers.Dequeue().Free();
        }
    }

    public partial class AudioEmitter
    {
        public AudioEmitter() { }
        public Vector3 Position { get; set; }
        public Vector3 Velocity { get; set; }
        public Vector3 Forward { get; set; } = Vector3.Forward;
        public Vector3 Up { get; set; } = Vector3.Up;
        public float DopplerScale { get; set; } = 1f;
    }

    public partial class AudioListener
    {
        public AudioListener() { }
        public Vector3 Position { get; set; }
        public Vector3 Velocity { get; set; }
        public Vector3 Forward { get; set; } = Vector3.Forward;
        public Vector3 Up { get; set; } = Vector3.Up;
    }

    /* the phone's microphone: one that hears silence */
    public sealed partial class Microphone
    {
        static Microphone defaultMicrophone;
        TimeSpan bufferDuration = TimeSpan.FromMilliseconds(1000);
        MicrophoneState state = MicrophoneState.Stopped;
        DateTime started;
        long delivered;
        internal Microphone(string name) { Name = name; }
        public readonly string Name;
        public static ReadOnlyCollection<Microphone> All => new ReadOnlyCollection<Microphone>(new[] { Default });
        public static Microphone Default => defaultMicrophone ??= new Microphone("Microphone");
        public MicrophoneState State => state;
        public TimeSpan BufferDuration
        {
            get => bufferDuration;
            set { if (value.TotalMilliseconds < 100 || value.TotalMilliseconds > 1000 || value.TotalMilliseconds % 10 != 0) throw new ArgumentOutOfRangeException(nameof(value)); bufferDuration = value; }
        }
        public int SampleRate => 16000;
        public bool IsHeadset => false;
        public event EventHandler<EventArgs> BufferReady;
        public int GetSampleSizeInBytes(TimeSpan duration) => (int)(duration.TotalSeconds * SampleRate) * 2;
        public TimeSpan GetSampleDuration(int sizeInBytes) => TimeSpan.FromSeconds(sizeInBytes / 2.0 / SampleRate);
        public void Start()
        {
            if (state == MicrophoneState.Started) return;
            state = MicrophoneState.Started;
            started = DateTime.UtcNow;
            delivered = 0;
            FrameworkDispatcher.Updating += Tick;
        }
        public void Stop() { state = MicrophoneState.Stopped; FrameworkDispatcher.Updating -= Tick; }
        void Tick()
        {
            if (state != MicrophoneState.Started) return;
            long due = (long)((DateTime.UtcNow - started).TotalMilliseconds / bufferDuration.TotalMilliseconds);
            if (due > delivered) { delivered = due; BufferReady?.Invoke(this, EventArgs.Empty); }
        }
        public int GetData(byte[] buffer) => GetData(buffer, 0, buffer.Length);
        public int GetData(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(count, GetSampleSizeInBytes(bufferDuration));
            Array.Clear(buffer, offset, n);
            return n;
        }
    }

    public sealed partial class InstancePlayLimitException : ExternalException
    {
        public InstancePlayLimitException() : base("Too many sounds are playing.") { }
    }
}
