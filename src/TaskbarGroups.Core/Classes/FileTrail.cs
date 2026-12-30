#nullable enable annotations

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// Finds a file or a folder again once it has been renamed, or moved within its drive.
    /// NTFS gives each one a number that goes with it, and never gives it to another one, so
    /// nothing has to be searched for and nothing that merely looks like it is taken for it.
    /// </summary>
    public static class FileTrail
    {
        /// <summary>What to remember a file by, or null on a drive that has no such number.</summary>
        public static string? Of(string path)
        {
            try
            {
                if (!Lasts(path)) return null;
                using SafeFileHandle file = CreateFile(path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
                return !file.IsInvalid && GetFileInformationByHandleEx(file, FileIdInfo, out FileId id, Marshal.SizeOf<FileId>())
                    ? $"{id.Volume:X16}:{id.High:X16}{id.Low:X16}" : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        }

        /// <summary>
        /// Where what was at <paramref name="path"/> is now, or null if it is gone. What was
        /// put in the Recycle Bin or in a folder of temporary files is gone, and so is what
        /// has another extension: an update that sets the old program aside does that.
        /// </summary>
        public static string? Where(string? trail, string path)
        {
            try
            {
                if (trail is not { Length: 49 } || trail[16] != ':' || !Lasts(path)) return null;
                var id = new FileIdDescriptor
                {
                    Size = Marshal.SizeOf<FileIdDescriptor>(), Type = ExtendedFileId,
                    High = Convert.ToUInt64(trail.Substring(17, 16), 16), Low = Convert.ToUInt64(trail.Substring(33), 16)
                };
                using SafeFileHandle drive = CreateFile(Path.GetPathRoot(path)!, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
                // The same letter can be another drive by now.
                if (drive.IsInvalid || !GetFileInformationByHandleEx(drive, FileIdInfo, out FileId root, Marshal.SizeOf<FileId>())
                    || root.Volume != Convert.ToUInt64(trail[..16], 16)) return null;

                using SafeFileHandle file = OpenFileById(drive, ref id, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FILE_FLAG_BACKUP_SEMANTICS);
                if (file.IsInvalid) return null;
                var name = new StringBuilder(1024);
                int length = GetFinalPathNameByHandle(file, name, name.Capacity, 0);
                if (length <= 0 || length >= name.Capacity) return null;

                string now = name.ToString();
                if (now.StartsWith(@"\\?\", StringComparison.Ordinal)) now = now[4..];
                return Path.IsPathRooted(now) && !IsIn(now, "$Recycle.Bin") && (!IsIn(now, "Temp") || IsIn(path, "Temp"))
                    && string.Equals(Path.GetExtension(now), Path.GetExtension(path), StringComparison.OrdinalIgnoreCase) ? now : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException) { return null; }
        }

        // The rest number their files anew, or by where they are written.
        private static bool Lasts(string path)
            => Path.GetPathRoot(path) is { Length: 3 } root && new DriveInfo(root) is { IsReady: true, DriveFormat: "NTFS" or "ReFS" };

        private static bool IsIn(string path, string folder)
            => (Path.GetDirectoryName(path) ?? "").Split('\\').Contains(folder, StringComparer.OrdinalIgnoreCase);

        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const int FileIdInfo = 18, ExtendedFileId = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct FileId { public ulong Volume, High, Low; }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdDescriptor { public int Size, Type; public ulong High, Low; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int what, out FileId id, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeFileHandle OpenFileById(SafeFileHandle drive, ref FileIdDescriptor id, uint access, FileShare share, IntPtr security, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, int length, uint flags);
    }
}
