using System;
using System.Reflection;
using System.Xml;

namespace WinePogue.Phone
{
    static class PhoneApp
    {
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
            Console.Error.WriteLine("phone: Silverlight apps are not supported yet");
            return 1;
        }
    }
}
