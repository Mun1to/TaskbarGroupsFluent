using System.Windows;
using TaskbarGroups.Core;
using DrawingBitmap = System.Drawing.Bitmap;

namespace TaskbarGroups.App.Helpers;

/// <summary>Asks for a file to take an icon from, for an app in a group or for the group itself.</summary>
internal static class IconFile
{
    /// <summary>
    /// The icon that was picked, at most <paramref name="size"/> pixels on its longer side.
    /// Null when the user thought better of it, or when nothing could be read from the
    /// file, and then <paramref name="unreadable"/> says so.
    /// </summary>
    public static DrawingBitmap? Pick(Window owner, string title, int size, out bool unreadable)
    {
        unreadable = false;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = Loc.Get("Loc_AppOpt_IconFilter") + "|" + PickedIcon.FileFilter
        };
        if (dialog.ShowDialog(owner) != true) return null;

        // A program or a library may hold many icons: the user picks which.
        int index = 0, count = PickedIcon.CountIcons(dialog.FileName);
        if (count > 1)
        {
            var picker = new IconPickerWindow(dialog.FileName, count) { Owner = owner };
            if (picker.ShowDialog() != true) return null;
            index = picker.SelectedIconIndex;
        }

        var picture = count == 0 ? null : PickedIcon.Load(dialog.FileName, index, size);
        unreadable = picture is null;

        // A drawing goes in whole. A photo is left as it is, to be cropped.
        if (picture is null || !SvgIcon.Is(dialog.FileName)) return picture;
        using (picture) return PickedIcon.Square(picture);
    }
}
