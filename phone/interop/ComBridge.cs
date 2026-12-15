// Microsoft.Phone.InteropServices: how the Windows Phone 7 apps allowed native code (Rovio's Angry Birds games on
// their Fusion engine, ...) reach it. Their native code is a Windows CE ARM library with COM classes; wine-pogue's
// coredll.dll loads it (CE's own loader and COREDLL.dll) and registers the class for this process, after which the
// app creates it as any COM class ([ComImport] classes of its interop assembly). Only on the ARM .NET runtime:
// uwptool.py marks an app with CE ARM libraries as an ARM app.
using System;
using System.IO;
using System.IO.IsolatedStorage;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Microsoft.Phone.InteropServices
{
    public static class ComBridge
    {
        [DllImport("coredll.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int wine_ce_register_com_dll(string path, ref Guid clsid, string appDir, string isolatedStore);

        /* the folder IsolatedStorageFile.GetUserStoreForApplication keeps the app's files in: CE code reaches it as
         * \Applications\Data\<app>\Data\IsolatedStore */
        static string IsolatedStoreRoot()
        {
            try
            {
                using var store = IsolatedStorageFile.GetUserStoreForApplication();
                var root = typeof(IsolatedStorageFile).GetProperty("RootDirectory", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(store) as string;
                return root;
            }
            catch (Exception e)
            {
                WinePogue.Phone.Log.Write("ComBridge: no isolated storage folder: " + e.Message);
                return null;
            }
        }

        // 0 when the class is registered, else the HRESULT (the app turns it into its own message)
        public static uint RegisterComDll(string componentDllName, Guid clsid)
        {
            if (componentDllName == null) throw new ArgumentNullException(nameof(componentDllName));
            string dir = AppContext.BaseDirectory.TrimEnd('\\', '/');
            string path = Path.IsPathRooted(componentDllName) ? componentDllName : Path.Combine(dir, componentDllName.TrimStart('\\', '/'));
            int hr;
            try
            {
                hr = wine_ce_register_com_dll(path, ref clsid, dir, IsolatedStoreRoot());
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException)
            {
                WinePogue.Phone.Log.Write("ComBridge: " + componentDllName + " needs the ARM phone runtime (" + e.Message + ")");
                hr = unchecked((int)0x8007000B);
            }
            WinePogue.Phone.Log.Write($"ComBridge: {componentDllName} class {clsid}: {(hr == 0 ? "registered" : $"error {hr:x8}")}");
            return unchecked((uint)hr);
        }
    }
}
