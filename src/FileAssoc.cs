// Stackshot - Per-user file associations (HKCU only; Windows keeps the final choice to the user).
// MIT License - https://github.com/rubenitx/stackshot
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Stackshot
{
    public sealed class AssocKind
    {
        public readonly string ProgId, FriendlyEs, FriendlyEn;
        public readonly string[] Exts;
        // The type's name as Explorer shows it, in the language in use when it is registered.
        public string Friendly { get { return I18n.T(FriendlyEs, FriendlyEn); } }
        public AssocKind(string progId, string friendlyEs, string friendlyEn, params string[] exts) { ProgId = progId; FriendlyEs = friendlyEs; FriendlyEn = friendlyEn; Exts = exts; }
    }

    // Stackshot is offered as an app for the extension: its own ProgID, an OpenWithProgids entry, and Capabilities with a
    // RegisteredApplications entry so it shows in Windows' default apps. UserChoice (the user's pick, protected by a hash)
    // is only ever read. Every key here is ours; nothing of another app is touched. Nothing is written unless asked.
    public static class FileAssoc
    {
        public static readonly AssocKind Image = new AssocKind("Stackshot.Image", "Archivo de imagen", "Image file", ShotStack.ImageExts);
        public static readonly AssocKind Markdown = new AssocKind("Stackshot.Markdown", "Documento Markdown", "Markdown document", ".md", ".markdown");
        public static readonly AssocKind Xml = new AssocKind("Stackshot.Xml", "Documento XML", "XML document", ".xml");
        // Cine masters: Windows' own player cannot decode them, Stackshot's can.
        public static readonly AssocKind Video = new AssocKind("Stackshot.Video", "V\u00EDdeo MKV", "MKV video", ".mkv");
        static readonly AssocKind[] All = { Markdown, Xml, Video, Image };

        const string Classes = @"Software\Classes\";
        const string CapKey = @"Software\Stackshot\Capabilities";
        const string RegApps = @"Software\RegisteredApplications";
        const string AppName = "Stackshot";

        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StockIconInfo
        {
            public uint Size;
            public IntPtr Icon;
            public int SystemImageIndex, IconIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
        }
        [DllImport("shell32.dll")] static extern int SHGetStockIconInfo(int id, uint flags, ref StockIconInfo info);

        // Pictures keep looking like pictures in Explorer even when Stackshot opens them: Windows' own picture
        // document (SIID_IMAGEFILES, SHGSI_ICONLOCATION). Documents and videos carry Stackshot's icon.
        static string Icon(AssocKind k)
        {
            if (k != Image) return "\"" + Installer.ExePath + "\",0";
            StockIconInfo info = new StockIconInfo();
            info.Size = (uint)Marshal.SizeOf(typeof(StockIconInfo));
            if (SHGetStockIconInfo(72, 0, ref info) == 0 && !string.IsNullOrEmpty(info.Path))
                return info.Path + "," + info.IconIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return System.IO.Path.Combine(Environment.SystemDirectory, "imageres.dll") + ",-132";
        }

        // Tests point the current user's registry somewhere else.
        internal static RegistryKey HkcuOverride { get; set; }
        static RegistryKey Hkcu { get { return HkcuOverride ?? Registry.CurrentUser; } }

        // The command Windows runs for a file: this copy, with the file as its only argument.
        public static string Command { get { return "\"" + Installer.ExePath + "\" \"%1\""; } }

        public static bool Registered(AssocKind k)
        {
            try
            {
                using (RegistryKey r = Hkcu.OpenSubKey(Classes + k.ProgId + @"\shell\open\command"))
                    return r != null;
            }
            catch { return false; }
        }

        // What Windows has chosen for the extension (read only).
        public static string ChosenProgId(string ext)
        {
            try
            {
                using (RegistryKey r = Hkcu.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\UserChoice"))
                    return r == null ? null : r.GetValue("ProgId") as string;
            }
            catch { return null; }
        }

        public static bool IsDefault(AssocKind k)
        {
            return string.Equals(ChosenProgId(k.Exts[0]), k.ProgId, StringComparison.OrdinalIgnoreCase);
        }

        // Registers (or, when already there, refreshes) the association. False when nothing was written.
        public static bool Enable(AssocKind k)
        {
            if (Settings.ReadOnly) return false;
            try
            {
                string cmd = Command, exe = Installer.ExePath;
                using (RegistryKey p = Hkcu.CreateSubKey(Classes + k.ProgId))
                {
                    p.SetValue("", k.Friendly);
                    using (RegistryKey i = p.CreateSubKey("DefaultIcon")) i.SetValue("", Icon(k));
                    using (RegistryKey o = p.CreateSubKey(@"shell\open"))
                    {
                        o.SetValue("FriendlyAppName", AppName);
                        using (RegistryKey c = o.CreateSubKey("command")) c.SetValue("", cmd);
                    }
                }
                foreach (string ext in k.Exts)
                    using (RegistryKey w = Hkcu.CreateSubKey(Classes + ext + @"\OpenWithProgids"))
                        w.SetValue(k.ProgId, "", RegistryValueKind.String);
                using (RegistryKey cap = Hkcu.CreateSubKey(CapKey))
                {
                    cap.SetValue("ApplicationName", AppName);
                    cap.SetValue("ApplicationDescription", I18n.T("Capturas de pantalla, v\u00EDdeo y GIF, con reproductor de v\u00EDdeo y visor de Markdown y XML",
                                                                  "Screenshots, video and GIF, with a video player and a Markdown and XML viewer"));
                    cap.SetValue("ApplicationIcon", "\"" + exe + "\",0");
                    using (RegistryKey fa = cap.CreateSubKey("FileAssociations"))
                        foreach (string ext in k.Exts) fa.SetValue(ext, k.ProgId);
                }
                using (RegistryKey ra = Hkcu.CreateSubKey(RegApps)) ra.SetValue(AppName, CapKey);
                Changed();
                ShotStack.Log("Asociaci\u00F3n registrada: " + k.ProgId);
                return true;
            }
            catch (Exception ex) { ShotStack.Log("Asociar " + k.ProgId + ": " + ex.Message); return false; }
        }

        // Removes only what Enable wrote. If Stackshot was the chosen app, Windows asks again next time.
        public static void Disable(AssocKind k)
        {
            if (Settings.ReadOnly) return;
            try
            {
                Hkcu.DeleteSubKeyTree(Classes + k.ProgId, false);
                foreach (string ext in k.Exts)
                {
                    using (RegistryKey w = Hkcu.OpenSubKey(Classes + ext + @"\OpenWithProgids", true))
                        if (w != null) w.DeleteValue(k.ProgId, false);
                    DropIfEmpty(Classes + ext + @"\OpenWithProgids");
                    DropIfEmpty(Classes + ext);
                }
                using (RegistryKey fa = Hkcu.OpenSubKey(CapKey + @"\FileAssociations", true))
                    if (fa != null) foreach (string ext in k.Exts) fa.DeleteValue(ext, false);
                // The last one out takes the registration with it.
                if (!Array.Exists(All, delegate(AssocKind a) { return Registered(a); }))
                {
                    Hkcu.DeleteSubKeyTree(CapKey, false);
                    DropIfEmpty(@"Software\Stackshot"); // only when nothing else of Stackshot is kept there
                    using (RegistryKey ra = Hkcu.OpenSubKey(RegApps, true))
                        if (ra != null) ra.DeleteValue(AppName, false);
                }
                Changed();
                ShotStack.Log("Asociaci\u00F3n quitada: " + k.ProgId);
            }
            catch (Exception ex) { ShotStack.Log("Quitar asociaci\u00F3n " + k.ProgId + ": " + ex.Message); }
        }

        static void DropIfEmpty(string path)
        {
            try
            {
                bool empty;
                using (RegistryKey r = Hkcu.OpenSubKey(path))
                {
                    if (r == null) return;
                    empty = r.SubKeyCount == 0 && r.ValueCount == 0;
                }
                if (empty) Hkcu.DeleteSubKey(path, false);
            }
            catch { }
        }

        static void Changed()
        {
            if (HkcuOverride != null) return;
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } // SHCNE_ASSOCCHANGED
        }

        // Both Explorer's Open with list and Windows Default apps need their registration.
        static bool LinksPresent(AssocKind k)
        {
            using (RegistryKey apps = Hkcu.OpenSubKey(RegApps))
            using (RegistryKey fa = Hkcu.OpenSubKey(CapKey + @"\FileAssociations"))
            {
                if (apps == null || !string.Equals(apps.GetValue(AppName) as string, CapKey, StringComparison.OrdinalIgnoreCase) || fa == null) return false;
                foreach (string ext in k.Exts)
                {
                    if (!string.Equals(fa.GetValue(ext) as string, k.ProgId, StringComparison.OrdinalIgnoreCase)) return false;
                    using (RegistryKey w = Hkcu.OpenSubKey(Classes + ext + @"\OpenWithProgids"))
                        if (w == null || w.GetValue(k.ProgId) == null) return false;
                }
                return true;
            }
        }

        static bool Matches(string key, string expected)
        {
            using (RegistryKey r = Hkcu.OpenSubKey(Classes + key))
                return r != null && string.Equals(r.GetValue("") as string, expected, StringComparison.OrdinalIgnoreCase);
        }

        // After an update or a move the exe may be somewhere else: refresh what is already registered (only ours).
        public static void Repair()
        {
            if (Settings.ReadOnly) return;
            foreach (AssocKind k in All)
            {
                try
                {
                    if (!Registered(k)) continue;
                    // Our ProgID (its name is ours) with another exe's command or icon, or without its capability entry
                    // (a registration cut halfway): written again in full.
                    if (Matches(k.ProgId + @"\shell\open\command", Command) && Matches(k.ProgId + @"\DefaultIcon", Icon(k)) && LinksPresent(k)) continue;
                    Enable(k);
                }
                catch (Exception ex) { ShotStack.Log("Reparar asociaci\u00F3n: " + ex.Message); }
            }
        }

        // Windows' own page, on Stackshot's entry when it can: choosing the default app is the user's decision.
        public static void OpenDefaultApps()
        {
            if (Settings.ReadOnly) return;
            foreach (string uri in new string[] { "ms-settings:defaultapps?registeredAppUser=" + AppName, "ms-settings:defaultapps" })
            {
                try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); return; }
                catch (Exception ex) { ShotStack.Log("Aplicaciones predeterminadas: " + ex.Message); }
            }
        }
    }
}
