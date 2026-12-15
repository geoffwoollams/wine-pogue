using System;
using System.Reflection;
using System.Xml;

namespace WinePogue.Phone
{
    static class PhoneApp
    {
        /* WMAppManifest.xml's DefaultTask NavigationPage (MainPage.xaml when there is none) */
        static string FirstPage()
        {
            try
            {
                string dir = AppContext.BaseDirectory;
                string path = System.IO.Path.Combine(dir, "WMAppManifest.xml");
                if (!System.IO.File.Exists(path)) path = Resources.FilePath(new Uri("Properties/WMAppManifest.xml", UriKind.Relative));
                if (path != null && System.IO.File.Exists(path))
                {
                    var doc = new XmlDocument();
                    doc.Load(path);
                    foreach (XmlElement e in doc.GetElementsByTagName("DefaultTask"))
                    {
                        var p = e.GetAttribute("NavigationPage");
                        if (!string.IsNullOrEmpty(p)) return p;
                    }
                }
            }
            catch (Exception e) { Console.Error.WriteLine("phone: WMAppManifest.xml: " + e.Message); }
            return "MainPage.xaml";
        }

        public static int Run(Type entry, Assembly asm, XmlDocument manifest)
        {
            if (typeof(Microsoft.Xna.Framework.Game).IsAssignableFrom(entry))
            {
                PhoneLifetime.Launching();
                Microsoft.Xna.Framework.Game game;
                try { game = (Microsoft.Xna.Framework.Game)Activator.CreateInstance(entry); }
                catch (TargetInvocationException e) { Console.Error.WriteLine("phone: the game could not start: " + e.InnerException); return 1; }
                using (game)
                    game.Run();
                PhoneLifetime.Closing();
                return 0;
            }
            if (typeof(System.Windows.Application).IsAssignableFrom(entry))
            {
                // a Silverlight app: its App, its services, then WMAppManifest's first page
                Resources.EntryAssembly = asm;
                string page = FirstPage();
                Console.Error.WriteLine("phone: Silverlight app, first page " + page);
                PhoneHost.RunSilverlight(() => Pages.Start(entry, page));
                PhoneLifetime.Closing();
                return 0;
            }
            Console.Error.WriteLine("phone: " + entry.FullName + " is neither an XNA game nor a Silverlight app");
            return 1;
        }
    }
}
