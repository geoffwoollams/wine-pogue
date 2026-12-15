// What the phone's Guide showed over a game: a message box (Windows' MessageDialog) and the keyboard input box (a small
// dialog of its own, with the title, the description, an edit box and OK/Cancel), and the pictures of gamers and
// achievements (drawn here, as Xbox LIVE's own aren't fetched).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WinePogue.Phone
{
    internal static class TextEntry
    {
        // the button chosen, or null when the message box was closed without one (the phone's Back button)
        internal static object Message(string title, string text, List<string> buttons, int focus)
        {
            try
            {
                var dlg = new Windows.UI.Popups.MessageDialog(text ?? "", title ?? "");
                for (int i = 0; i < buttons.Count; i++) dlg.Commands.Add(new Windows.UI.Popups.UICommand(buttons[i]) { Id = i });
                if (focus >= 0 && focus < buttons.Count) dlg.DefaultCommandIndex = (uint)focus;
                var cmd = System.WindowsRuntimeSystemExtensions.AsTask(dlg.ShowAsync()).GetAwaiter().GetResult();
                return cmd?.Id is int n ? (int?)n : null;
            }
            catch (Exception e)
            {
                Log.Write("message box not shown (" + e.Message + "): " + title + ": " + text);
                return (int?)Math.Max(0, Math.Min(focus, buttons.Count - 1));
            }
        }

        // the text entered, or null when cancelled
        internal static object Ask(string title, string description, string defaultText, bool password)
        {
            string result = null;
            var t = new Thread(() => result = new InputDialog(title, description, defaultText, password).Run());
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return result;
        }

        sealed class InputDialog
        {
            const int IDOK = 1, IDCANCEL = 2, ID_EDIT = 100, ID_TEXT = 101;
            const uint WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_TABSTOP = 0x00010000, WS_BORDER = 0x00800000;
            const uint WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000;
            const uint DS_MODALFRAME = 0x80, DS_SETFONT = 0x40, DS_CENTER = 0x800, ES_AUTOHSCROLL = 0x80, ES_PASSWORD = 0x20;
            const uint BS_DEFPUSHBUTTON = 1, SS_LEFT = 0;
            const uint WM_INITDIALOG = 0x110, WM_COMMAND = 0x111, EM_SETSEL = 0xB1;
            readonly string title, description, text; readonly bool password;
            string result;
            DlgProc proc;

            internal InputDialog(string title, string description, string text, bool password)
            { this.title = title ?? ""; this.description = description ?? ""; this.text = text ?? ""; this.password = password; }

            delegate IntPtr DlgProc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DialogBoxIndirectParamW(IntPtr inst, byte[] template, IntPtr owner, DlgProc proc, IntPtr param);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetDlgItemTextW(IntPtr dlg, int id, string text);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetDlgItemTextW(IntPtr dlg, int id, StringBuilder text, int max);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowTextW(IntPtr hwnd, string text);
            [DllImport("user32.dll")] static extern bool EndDialog(IntPtr dlg, IntPtr result);
            [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr dlg, int id);
            [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
            [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr hwnd);
            [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

            internal string Run()
            {
                proc = Proc;
                var r = DialogBoxIndirectParamW(IntPtr.Zero, Template(), IntPtr.Zero, proc, IntPtr.Zero);
                GC.KeepAlive(proc);
                return r == (IntPtr)IDOK ? result : null;
            }

            IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp)
            {
                switch (msg)
                {
                    case WM_INITDIALOG:
                        SetWindowTextW(hwnd, title);
                        SetDlgItemTextW(hwnd, ID_TEXT, description);
                        SetDlgItemTextW(hwnd, ID_EDIT, text);
                        var edit = GetDlgItem(hwnd, ID_EDIT);
                        SendMessageW(edit, EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
                        SetWindowPos(hwnd, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002);   /* topmost, over a full screen game */
                        SetForegroundWindow(hwnd);
                        SetFocus(edit);
                        return IntPtr.Zero;   /* the focus was set */
                    case WM_COMMAND:
                        int id = (int)wp & 0xffff;
                        if (id == IDOK)
                        {
                            var sb = new StringBuilder(4096);
                            GetDlgItemTextW(hwnd, ID_EDIT, sb, sb.Capacity);
                            result = sb.ToString();
                            EndDialog(hwnd, (IntPtr)IDOK);
                            return (IntPtr)1;
                        }
                        if (id == IDCANCEL) { EndDialog(hwnd, (IntPtr)IDCANCEL); return (IntPtr)1; }
                        break;
                }
                return IntPtr.Zero;
            }

            // DLGTEMPLATE + 4 DLGITEMTEMPLATEs (dialog units)
            byte[] Template()
            {
                var ms = new MemoryStream(); var w = new BinaryWriter(ms);
                w.Write(WS_POPUP | WS_CAPTION | WS_SYSMENU | DS_MODALFRAME | DS_SETFONT | DS_CENTER);
                w.Write(0u); w.Write((ushort)4);
                w.Write((short)0); w.Write((short)0); w.Write((short)240); w.Write((short)82);
                w.Write((ushort)0); w.Write((ushort)0); Str(w, "");          /* no menu, the default class, the title later */
                w.Write((ushort)9); Str(w, "MS Shell Dlg");
                Item(w, WS_CHILD | WS_VISIBLE | SS_LEFT, 8, 7, 224, 24, ID_TEXT, 0x0082);
                Item(w, WS_CHILD | WS_VISIBLE | WS_TABSTOP | WS_BORDER | ES_AUTOHSCROLL | (password ? ES_PASSWORD : 0), 8, 34, 224, 14, ID_EDIT, 0x0081);
                Item(w, WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_DEFPUSHBUTTON, 128, 58, 50, 16, IDOK, 0x0080, "OK");
                Item(w, WS_CHILD | WS_VISIBLE | WS_TABSTOP, 182, 58, 50, 16, IDCANCEL, 0x0080, "Cancel");
                return ms.ToArray();
            }

            static void Str(BinaryWriter w, string s) { foreach (var c in s) w.Write((ushort)c); w.Write((ushort)0); }
            static void Item(BinaryWriter w, uint style, short x, short y, short cx, short cy, int id, ushort cls, string text = "")
            {
                while (w.BaseStream.Position % 4 != 0) w.Write((byte)0);
                w.Write(style); w.Write(0u);
                w.Write(x); w.Write(y); w.Write(cx); w.Write(cy); w.Write((ushort)id);
                w.Write((ushort)0xffff); w.Write(cls);
                Str(w, text);
                w.Write((ushort)0);
            }
        }
    }

    internal static class Pictures
    {
        // a gamer picture: a figure on a colour of the gamertag's own
        internal static byte[] Gamer(string tag)
        {
            uint h = 2166136261; foreach (var c in tag ?? "") { h ^= c; h *= 16777619; }
            byte br = (byte)(60 + (h & 0x7f)), bg = (byte)(60 + ((h >> 8) & 0x7f)), bb = (byte)(60 + ((h >> 16) & 0x7f));
            const int n = 64; var px = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float hx = x - 31.5f, hy = y - 24f, sx = x - 31.5f, sy = y - 66f;
                    bool head = hx * hx + hy * hy < 13 * 13, body = sx * sx / (26f * 26f) + sy * sy / (24f * 24f) < 1;
                    Put(px, n, x, y, head || body ? (byte)235 : br, head || body ? (byte)235 : bg, head || body ? (byte)235 : bb, 255);
                }
            return Png.Encode(px, n, n);
        }

        // an achievement's picture: a gold medal with a star, grey until it is earned
        internal static byte[] Achievement(string key, bool earned)
        {
            const int n = 64; var px = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - 31.5f, dy = y - 31.5f, r = (float)Math.Sqrt(dx * dx + dy * dy);
                    double a = Math.Atan2(dy, dx) + Math.PI / 2, k = Math.Cos(2.5 * a);   /* a five-pointed star */
                    bool star = r < 10 + 9 * Math.Pow(Math.Max(0, k), 3);
                    byte v; byte g;
                    if (r > 30) { Put(px, n, x, y, 0, 0, 0, 0); continue; }
                    if (r > 26) { v = 150; g = 110; }
                    else if (star) { v = 255; g = 240; }
                    else { v = 215; g = 170; }
                    if (earned) Put(px, n, x, y, v, g, (byte)(g / 4), 255);
                    else { byte grey = (byte)((v + g) / 2 - 40); Put(px, n, x, y, grey, grey, grey, 255); }
                }
            return Png.Encode(px, n, n);
        }

        static void Put(byte[] px, int n, int x, int y, byte r, byte g, byte b, byte a)
        { int i = (y * n + x) * 4; px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = a; }
    }

    internal static class Png
    {
        static uint[] crcTable;

        internal static byte[] Encode(byte[] rgba, int w, int h)
        {
            var raw = new MemoryStream();
            for (int y = 0; y < h; y++) { raw.WriteByte(0); raw.Write(rgba, y * w * 4, w * 4); }
            var data = raw.ToArray();
            var z = new MemoryStream();
            z.WriteByte(0x78); z.WriteByte(0x9c);
            using (var d = new DeflateStream(z, CompressionLevel.Optimal, true)) d.Write(data, 0, data.Length);
            uint a = 1, b = 0;
            foreach (var x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
            Be(z, (b << 16) | a);
            var png = new MemoryStream();
            png.Write(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }, 0, 8);
            var ihdr = new MemoryStream(); Be(ihdr, (uint)w); Be(ihdr, (uint)h); ihdr.Write(new byte[] { 8, 6, 0, 0, 0 }, 0, 5);
            Chunk(png, "IHDR", ihdr.ToArray());
            Chunk(png, "IDAT", z.ToArray());
            Chunk(png, "IEND", Array.Empty<byte>());
            return png.ToArray();
        }

        static void Be(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }

        static void Chunk(Stream s, string type, byte[] data)
        {
            Be(s, (uint)data.Length);
            var t = Encoding.ASCII.GetBytes(type);
            s.Write(t, 0, 4); s.Write(data, 0, data.Length);
            if (crcTable == null)
            {
                var tab = new uint[256];
                for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1; tab[n] = c; }
                crcTable = tab;
            }
            uint crc = 0xffffffff;
            foreach (var x in t) crc = crcTable[(crc ^ x) & 0xff] ^ (crc >> 8);
            foreach (var x in data) crc = crcTable[(crc ^ x) & 0xff] ^ (crc >> 8);
            Be(s, crc ^ 0xffffffff);
        }
    }
}
