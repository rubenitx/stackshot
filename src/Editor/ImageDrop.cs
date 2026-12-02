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
        // Only inspect names while the cursor moves: a drop can come from a slow network share.
        internal static string[] Files(object data)
        {
            string[] files = data as string[];
            if (files == null || files.Length == 0 || Editor.DraggingImageOut) return null;
            foreach (string file in files)
                if (string.IsNullOrEmpty(file) || !Array.Exists(ShotStack.ImageExts,
                    delegate(string ext) { return file.EndsWith(ext, StringComparison.OrdinalIgnoreCase); })) return null;
            return files;
        }

        internal static bool Open(ShotStack owner, string[] files, string current)
        {
            bool opened = false;
            foreach (string file in files)
            {
                if (!File.Exists(file)) continue;
                if (string.Equals(current, file, StringComparison.OrdinalIgnoreCase)) { opened = true; continue; }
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
