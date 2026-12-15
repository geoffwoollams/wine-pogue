// WinePogue.XapHost.exe: starts a Windows Phone 7 / 8.0 app (.xap) installed by uwptool.py. It sits in the app's
// folder; mscoree gives it wine-pogue's phone runtime (Wine's share/wine/phone: XNA, System.Windows, Microsoft.Phone).
// The app's AppManifest.xaml names its assembly and entry type: an XNA Game, or a Silverlight Application.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.Versioning;
using System.Xml;

[assembly: TargetFramework(".NETCore,Version=v5.0", FrameworkDisplayName = "wine-pogue phone host")]

namespace WinePogue.Phone
{
    static class XapHost
    {
        [STAThread]
        static int Main(string[] args)
        {
            // POGUE_PHONE_EXCEPTIONS=1: every exception, even those the app catches, in the log
            if (Environment.GetEnvironmentVariable("POGUE_PHONE_EXCEPTIONS") == "1")
                AppDomain.CurrentDomain.FirstChanceException += (s, e) => Console.Error.WriteLine("phone: exception: " + e.Exception.GetType().Name + ": " + e.Exception.Message + "\n" + string.Join("\n", System.Linq.Enumerable.Take(new System.Diagnostics.StackTrace(1, false).ToString().Split('\n'), 8)));

            string dir = AppContext.BaseDirectory;
            // an app built against Silverlight's own assemblies (mscorlib 2.0.5.0 ...) gets the runtime's of the same name
            // (not for a culture's resources, which are looked for and may be missing: asking for them again by name
            // came back here without end, and the stack overflowed when PAC-MAN read a save it hadn't made yet)
            var resolving = new System.Collections.Generic.HashSet<string>();
            AssemblyLoadContext.Default.Resolving += (ctx, name) =>
            {
                if (!string.IsNullOrEmpty(name.CultureName) || name.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
                lock (resolving) if (!resolving.Add(name.Name)) return null;
                try
                {
                    try { return ctx.LoadFromAssemblyName(new AssemblyName(name.Name)); } catch { }
                    var local = Path.Combine(dir, name.Name + ".dll");
                    return File.Exists(local) ? ctx.LoadFromAssemblyPath(local) : null;
                }
                finally { lock (resolving) resolving.Remove(name.Name); }
            };
            if (Environment.GetEnvironmentVariable("POGUE_PHONE_TRACE") == "1")
            {
                Console.Error.WriteLine("phone: trace: process " + System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName);
                AppDomain.CurrentDomain.AssemblyLoad += (s, e) => Console.Error.WriteLine("phone: trace: loaded " + e.LoadedAssembly.FullName + " from " + e.LoadedAssembly.Location);
            }
            var manifest = new XmlDocument();
            manifest.Load(Path.Combine(dir, "AppManifest.xaml"));
            var root = manifest.DocumentElement;
            string asmName = root.GetAttribute("EntryPointAssembly"), typeName = root.GetAttribute("EntryPointType");
            Console.Error.WriteLine($"phone: starting {typeName} from {asmName}");
            var asm = Assembly.Load(new AssemblyName(asmName));
            var type = asm.GetType(typeName, true);
            return PhoneApp.Run(type, asm, manifest);
        }
    }
}
