// Microsoft.Phone.InteropServices.Marshal and GCHandle: Windows Phone 7's own copies of the .NET interop helpers,
// which apps with native code use to hand buffers to it (Angry Birds Rio's Fusion engine reads its data files and
// fills its vertex buffers through them). Both pass straight on to System.Runtime.InteropServices.
using System;
using SRI = System.Runtime.InteropServices;

namespace Microsoft.Phone.InteropServices
{
    public sealed class GCHandle
    {
        SRI.GCHandle handle;

        GCHandle(object value, SRI.GCHandleType type) { handle = SRI.GCHandle.Alloc(value, type); }

        public static GCHandle Alloc(object value) => new GCHandle(value, SRI.GCHandleType.Normal);
        public static GCHandle Alloc(object value, SRI.GCHandleType type) => new GCHandle(value, type);

        public bool IsAllocated => handle.IsAllocated;
        public object Target { get => handle.Target; set => handle.Target = value; }
        public IntPtr AddrOfPinnedObject() => handle.AddrOfPinnedObject();
        public void Free() { if (handle.IsAllocated) handle.Free(); }
        public static IntPtr ToIntPtr(GCHandle value) => SRI.GCHandle.ToIntPtr(value.handle);
    }

    public static class Marshal
    {
        public static void Copy(byte[] source, int startIndex, IntPtr destination, int length) => SRI.Marshal.Copy(source, startIndex, destination, length);
        public static void Copy(char[] source, int startIndex, IntPtr destination, int length) => SRI.Marshal.Copy(source, startIndex, destination, length);
        public static void Copy(short[] source, int startIndex, IntPtr destination, int length) => SRI.Marshal.Copy(source, startIndex, destination, length);
        public static void Copy(int[] source, int startIndex, IntPtr destination, int length) => SRI.Marshal.Copy(source, startIndex, destination, length);
        public static void Copy(long[] source, int startIndex, IntPtr destination, int length) => SRI.Marshal.Copy(source, startIndex, destination, length);
        public static void Copy(float[] source, int startIndex, IntPtr destination, int length) => SRI.Marshal.Copy(source, startIndex, destination, length);
        public static void Copy(double[] source, int startIndex, IntPtr destination, int length) => SRI.Marshal.Copy(source, startIndex, destination, length);
        public static void Copy(IntPtr source, byte[] destination, int startIndex, int length) => SRI.Marshal.Copy(source, destination, startIndex, length);
        public static void Copy(IntPtr source, char[] destination, int startIndex, int length) => SRI.Marshal.Copy(source, destination, startIndex, length);
        public static void Copy(IntPtr source, short[] destination, int startIndex, int length) => SRI.Marshal.Copy(source, destination, startIndex, length);
        public static void Copy(IntPtr source, int[] destination, int startIndex, int length) => SRI.Marshal.Copy(source, destination, startIndex, length);
        public static void Copy(IntPtr source, long[] destination, int startIndex, int length) => SRI.Marshal.Copy(source, destination, startIndex, length);
        public static void Copy(IntPtr source, float[] destination, int startIndex, int length) => SRI.Marshal.Copy(source, destination, startIndex, length);
        public static void Copy(IntPtr source, double[] destination, int startIndex, int length) => SRI.Marshal.Copy(source, destination, startIndex, length);

        // given a Type (Fusion passes typeof(T)) the size of that type, else the size of the object's type
        public static int SizeOf(object structure)
        {
            if (structure == null) throw new ArgumentNullException(nameof(structure));
            return structure is Type type ? SRI.Marshal.SizeOf(type) : SRI.Marshal.SizeOf(structure);
        }
        public static int SizeOf(Type t) => SRI.Marshal.SizeOf(t);

        public static IntPtr AllocHGlobal(int cb) => SRI.Marshal.AllocHGlobal(cb);
        public static void FreeHGlobal(IntPtr hglobal) => SRI.Marshal.FreeHGlobal(hglobal);
        public static string PtrToStringUni(IntPtr ptr) => SRI.Marshal.PtrToStringUni(ptr);
        public static string PtrToStringUni(IntPtr ptr, int len) => SRI.Marshal.PtrToStringUni(ptr, len);
        public static IntPtr StringToHGlobalUni(string s) => SRI.Marshal.StringToHGlobalUni(s);
        public static byte ReadByte(IntPtr ptr, int ofs) => SRI.Marshal.ReadByte(ptr, ofs);
        public static int ReadInt32(IntPtr ptr, int ofs) => SRI.Marshal.ReadInt32(ptr, ofs);
        public static void WriteByte(IntPtr ptr, int ofs, byte val) => SRI.Marshal.WriteByte(ptr, ofs, val);
        public static void WriteInt32(IntPtr ptr, int ofs, int val) => SRI.Marshal.WriteInt32(ptr, ofs, val);
        public static object PtrToStructure(IntPtr ptr, Type structureType) => SRI.Marshal.PtrToStructure(ptr, structureType);
        public static void StructureToPtr(object structure, IntPtr ptr, bool fDeleteOld) => SRI.Marshal.StructureToPtr(structure, ptr, fDeleteOld);
        public static int GetLastWin32Error() => SRI.Marshal.GetLastWin32Error();
    }
}
