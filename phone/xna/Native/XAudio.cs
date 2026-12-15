// XAudio2 (xaudio2_9), called through its COM tables: XNA's SoundEffect and DynamicSoundEffectInstance play on it.
using System;
using System.Runtime.InteropServices;

namespace WinePogue.Phone.Native
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct XAUDIO2_BUFFER
    {
        public uint Flags, AudioBytes; public IntPtr pAudioData; public uint PlayBegin, PlayLength, LoopBegin, LoopLength, LoopCount; public IntPtr pContext;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct XAUDIO2_VOICE_STATE { public IntPtr pCurrentBufferContext; public uint BuffersQueued; public ulong SamplesPlayed; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct XAUDIO2_VOICE_DETAILS { public uint CreationFlags, ActiveFlags, InputChannels, InputSampleRate; }

    internal static unsafe class XAudio2
    {
        public const uint END_OF_STREAM = 0x40, LOOP_INFINITE = 255, VOICE_NOSAMPLESPLAYED = 0x100;
        [DllImport("xaudio2_9.dll")]
        public static extern int XAudio2Create(IntPtr* xaudio, uint flags, uint processor);

        static void** V(IntPtr p) => Com.Vt(p);
        public static int CreateSourceVoice(IntPtr x, IntPtr* voice, byte* format, uint flags, float maxRatio)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, byte*, uint, float, IntPtr, IntPtr, IntPtr, int>)V(x)[5])(x, voice, format, flags, maxRatio, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        public static int CreateMasteringVoice(IntPtr x, IntPtr* voice)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, uint, uint, uint, IntPtr, IntPtr, int, int>)V(x)[7])(x, voice, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, 6 /* AudioCategory_GameEffects */);
        public static int StartEngine(IntPtr x) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(x)[8])(x);
        public static void StopEngine(IntPtr x) => ((delegate* unmanaged[Stdcall]<IntPtr, void>)V(x)[9])(x);

        // IXAudio2Voice (no IUnknown)
        public static void GetVoiceDetails(IntPtr v, XAUDIO2_VOICE_DETAILS* d) => ((delegate* unmanaged[Stdcall]<IntPtr, XAUDIO2_VOICE_DETAILS*, void>)V(v)[0])(v, d);
        public static int SetVolume(IntPtr v, float volume) => ((delegate* unmanaged[Stdcall]<IntPtr, float, uint, int>)V(v)[12])(v, volume, 0);
        public static int SetOutputMatrix(IntPtr v, IntPtr dest, uint src, uint dst, float* matrix)
            => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, float*, uint, int>)V(v)[16])(v, dest, src, dst, matrix, 0);
        public static void DestroyVoice(IntPtr v) => ((delegate* unmanaged[Stdcall]<IntPtr, void>)V(v)[18])(v);
        // IXAudio2SourceVoice
        public static int Start(IntPtr v) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int>)V(v)[19])(v, 0, 0);
        public static int Stop(IntPtr v) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int>)V(v)[20])(v, 0, 0);
        public static int SubmitSourceBuffer(IntPtr v, XAUDIO2_BUFFER* b) => ((delegate* unmanaged[Stdcall]<IntPtr, XAUDIO2_BUFFER*, IntPtr, int>)V(v)[21])(v, b, IntPtr.Zero);
        public static int FlushSourceBuffers(IntPtr v) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(v)[22])(v);
        public static int ExitLoop(IntPtr v) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)V(v)[24])(v, 0);
        public static void GetState(IntPtr v, XAUDIO2_VOICE_STATE* s, uint flags) => ((delegate* unmanaged[Stdcall]<IntPtr, XAUDIO2_VOICE_STATE*, uint, void>)V(v)[25])(v, s, flags);
        public static int SetFrequencyRatio(IntPtr v, float ratio) => ((delegate* unmanaged[Stdcall]<IntPtr, float, uint, int>)V(v)[26])(v, ratio, 0);
    }
}
