// Stackshot - Drop local image files on the home window or image editor.
// MIT License - https://github.com/rubenitx/stackshot
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace Stackshot
{
    static class ImageDrop
    {
        // Pictures the editor cannot open but the home window still takes, opened the way the mascot opens them: a GIF in
        // the player (or its Windows app), a WebP in its Windows app.
        static readonly string[] Shown = { ".gif", ".webp" };

        // Only inspect names while the cursor moves: a drop can come from a slow network share.
        internal static string[] Files(object data) { return Files(data, false); }

        internal static string[] Files(object data, bool shown)
        {
            string[] files = data as string[];
            if (files == null || files.Length == 0 || Editor.DraggingImageOut) return null;
            foreach (string file in files)
                if (string.IsNullOrEmpty(file) || !(Editable(file) || (shown && Has(Shown, file)))) return null;
            return files;
        }

        internal static bool Editable(string file) { return Has(ShotStack.ImageExts, file); }

        static bool Has(string[] exts, string file)
        {
            return Array.Exists(exts, delegate(string ext) { return file.EndsWith(ext, StringComparison.OrdinalIgnoreCase); });
        }

        internal static bool Open(ShotStack owner, string[] files, string current)
        {
            bool opened = false;
            foreach (string file in files)
            {
                if (!File.Exists(file)) continue;
                if (string.Equals(current, file, StringComparison.OrdinalIgnoreCase)) { opened = true; continue; }
                if (!Editable(file))
                {
                    if (owner != null) { owner.OpenMedia(file); opened = true; }
                    continue;
                }
                if (owner != null)
                {
                    if (owner.OpenEditor(file)) opened = true;
                    else owner.Notify(I18n.T("No se pudo abrir", "Could not open"), Path.GetFileName(file));
                    continue;
                }
                // A standalone --edit process exits when its first editor closes. Give each dropped file its own lifetime.
                try
                {
                    using (Process child = Process.Start(new ProcessStartInfo(Installer.ExePath, "--edit " + Recorder.Quote(file))
                        { UseShellExecute = false })) { opened = true; }
                }
                catch (Exception ex)
                {
                    Dialogs.Show(I18n.Fmt("No se pudo abrir {0}.\n\n{1}", "Could not open {0}.\n\n{1}",
                        Path.GetFileName(file), ex.Message), "Stackshot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            return opened;
        }
    }
}
