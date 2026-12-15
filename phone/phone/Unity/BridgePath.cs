// Path for Unity's WinRTBridge.dll (Unity 4.5 and later for Windows Phone 8): the host points the bridge's own uses of
// System.IO.Path here (WinePogue.Phone.UnityBridge, in the host). The bridge tells Unity's native player the assembly
// of a value's type as Path.ChangeExtension(type.Module.Name, ".dll"), and the player knows the core types (int,
// float, string, ...) only as mscorlib.dll's, as they are on the phone. On .NET Core their module is
// System.Private.CoreLib.dll: the player then found no class for them and crashed (Bad Piggies, when a coroutine
// yields a number, as when a contraption breaks apart).
namespace WinRTBridge
{
    public static class Path
    {
        public static string ChangeExtension(string path, string extension)
        {
            string changed = System.IO.Path.ChangeExtension(path, extension);
            if (System.Environment.GetEnvironmentVariable("POGUE_PHONE_TRACE") == "1") System.Console.Error.WriteLine("phone: trace: WinRTBridge names " + changed);
            return string.Equals(changed, "System.Private.CoreLib.dll", System.StringComparison.OrdinalIgnoreCase) ? "mscorlib.dll" : changed;
        }

        public static string GetFileNameWithoutExtension(string path) => System.IO.Path.GetFileNameWithoutExtension(path);
        public static string GetFileName(string path) => System.IO.Path.GetFileName(path);
        public static string GetExtension(string path) => System.IO.Path.GetExtension(path);
        public static string GetDirectoryName(string path) => System.IO.Path.GetDirectoryName(path);
        public static string Combine(string a, string b) => System.IO.Path.Combine(a, b);
    }
}
