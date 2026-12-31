#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// A launchable application from the Windows Shell "AppsFolder" — the exact
    /// list the Start Menu shows. Covers UWP <em>and</em> Win32 apps uniformly,
    /// already curated (no uninstallers/documentation), and launched the same way
    /// via <c>shell:AppsFolder\{LaunchId}</c>.
    /// </summary>
    public class AppCatalogEntry
    {
        public string DisplayName { get; set; } = "";
        public string LaunchId { get; set; } = ""; // AUMID / parsing name under AppsFolder

        /// <summary>
        /// Someone's shortcut to the app rather than the app: the list shows both under the
        /// same id, and Windows gives the shortcut's name and a blank page for an icon.
        /// </summary>
        internal bool IsShortcutToIt { get; set; }
    }

    /// <summary>
    /// Reads the shell's app catalog and resolves icons through the shell's own
    /// image pipeline (<c>IShellItemImageFactory</c>) — the same icons the Start
    /// Menu shows, correct for every app type, with no shortcut-arrow overlay and
    /// no need to resolve shortcut targets or handle launcher stubs ourselves.
    /// </summary>
    public static class AppCatalog
    {
        // ---- P/Invoke ----
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(
            string pszPath, IntPtr pbc, in Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out object ppv);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, ref BITMAP lpvObject);

        [DllImport("gdi32.dll")]
        private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint startScan, uint scanLines,
            IntPtr bits, ref BITMAPINFOHEADER bmi, uint usage);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        // Extracts an icon straight from a PE file's resources at a requested size —
        // bypasses the (sometimes stale/generic) system image list.
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int PrivateExtractIcons(string szFileName, int nIconIndex,
            int cxIcon, int cyIcon, IntPtr[] phicon, int[] piconid, int nIcons, int flags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(in Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr pszPath);

        private static string? GetKnownFolderPath(Guid kfId)
        {
            IntPtr pPath = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(in kfId, 0, IntPtr.Zero, out pPath) == 0 && pPath != IntPtr.Zero)
                    return Marshal.PtrToStringUni(pPath);
                return null;
            }
            catch { return null; }
            finally { if (pPath != IntPtr.Zero) Marshal.FreeCoTaskMem(pPath); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int bmType, bmWidth, bmHeight, bmWidthBytes;
            public ushort bmPlanes, bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight; // biHeight < 0 asks for top-down rows
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx, cy; public SIZE(int w, int h) { cx = w; cy = h; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        private static readonly Guid IID_IShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        private static readonly Guid IID_IShellItem2 = new("7e9fb0d3-919f-4307-ab2e-9b1860310c93");
        // PKEY_Link_Arguments: what an AppsFolder entry passes to the path it launches.
        private static readonly PROPERTYKEY PKEY_Link_Arguments =
            new() { fmtid = new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"), pid = 100 };

        // PKEY_Link_TargetParsingPath: the target path an AppsFolder entry launches.
        private static readonly PROPERTYKEY PKEY_Link_TargetParsingPath =
            new() { fmtid = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), pid = 2 };
        private static readonly Guid IID_IEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
        private static readonly Guid IID_IShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
        private static readonly Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, in Guid bhid, in Guid riid,
                [MarshalAs(UnmanagedType.Interface)] out object ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(SIGDN sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        // IShellItem2 — we only need GetString (property store), so slots 6-14 are
        // vtable placeholders that we never call. Declaration order must match the
        // COM vtable so GetString lands on the right slot.
        [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem2
        {
            void _BindToHandler(); void _GetParent(); void _GetDisplayName();
            void _GetAttributes(); void _Compare();                 // IShellItem  (1-5)
            void _GetPropertyStore(); void _GetPropertyStoreWithCreateObject();
            void _GetPropertyStoreForKeys(); void _GetPropertyDescriptionList();
            void _Update(); void _GetProperty(); void _GetCLSID();
            void _GetFileTime(); void _GetInt32();                   // IShellItem2 (6-14)
            [PreserveSig] int GetString(in PROPERTYKEY key,
                [MarshalAs(UnmanagedType.LPWStr)] out string ppsz);  // slot 15
        }

        [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumShellItems
        {
            [PreserveSig] int Next(uint celt, out IShellItem rgelt, out uint pceltFetched);
            [PreserveSig] int Skip(uint celt);
            [PreserveSig] int Reset();
            void Clone(out IEnumShellItems ppenum);
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        private enum SIGDN : uint
        {
            NORMALDISPLAY = 0,
            PARENTRELATIVEPARSING = 0x80018001,
        }

        private const int SIIGBF_BIGGERSIZEOK = 0x1;

        // ---- Public API ----

        /// <summary>Enumerates installed apps from the shell AppsFolder (STA COM).</summary>
        public static List<AppCatalogEntry> Enumerate()
        {
            List<AppCatalogEntry> result = new();
            var sta = new Thread(() => result = EnumerateCore()) { IsBackground = true };
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start();
            sta.Join();
            return result;
        }

        private static List<AppCatalogEntry> EnumerateCore()
        {
            var list = new List<AppCatalogEntry>();
            try
            {
                Guid itemIid = IID_IShellItem;
                SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, in itemIid, out object appsObj);
                var apps = (IShellItem)appsObj;

                Guid bhid = BHID_EnumItems, enumIid = IID_IEnumShellItems;
                apps.BindToHandler(IntPtr.Zero, in bhid, in enumIid, out object enumObj);
                var e = (IEnumShellItems)enumObj;

                while (e.Next(1, out IShellItem item, out uint fetched) == 0 && fetched == 1)
                {
                    try
                    {
                        item.GetDisplayName(SIGDN.NORMALDISPLAY, out string name);
                        item.GetDisplayName(SIGDN.PARENTRELATIVEPARSING, out string id);
                        if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id) && !IsNoise(name, id))
                            list.Add(new AppCatalogEntry { DisplayName = name, LaunchId = id, IsShortcutToIt = PointsAt(item, id) });
                    }
                    catch { /* skip items we can't read */ }
                    finally { if (item != null) Marshal.ReleaseComObject(item); }
                }

                Marshal.ReleaseComObject(e);
                Marshal.ReleaseComObject(apps);
            }
            catch { /* return whatever we gathered */ }
            return WithoutShortcutsToThem(list);
        }

        /// <summary>
        /// The list without the shortcuts to an app that is in it as itself. One whose app is
        /// not there stays: it is all there is of it.
        /// </summary>
        internal static List<AppCatalogEntry> WithoutShortcutsToThem(List<AppCatalogEntry> list)
        {
            var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in list)
                if (!entry.IsShortcutToIt) own.Add(entry.LaunchId);
            return list.FindAll(entry => !entry.IsShortcutToIt || !own.Contains(entry.LaunchId));
        }

        // Whether an entry of the list is a shortcut to the Store app of that same id.
        private static bool PointsAt(IShellItem item, string id)
        {
            if (!id.Contains('!')) return false;
            try
            {
                PROPERTYKEY key = PKEY_Link_TargetParsingPath;
                return ((IShellItem2)item).GetString(in key, out string target) == 0
                       && string.Equals(target, id, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // Hide AppsFolder entries that aren't launchable apps: web links, documentation,
        // release notes, management console snap-ins (.msc), and uninstallers.
        // Real apps (including packaged Store apps, KnownFolder desktop apps, and system
        // tools like Settings, File Explorer or PowerShell) are preserved.
        /// <summary>Whether an app of that list is still installed.</summary>
        public static bool Has(string launchId)
        {
            IntPtr item = ShellFolder.IdList("shell:AppsFolder\\" + launchId);
            if (item == IntPtr.Zero) return false;
            Marshal.FreeCoTaskMem(item);
            return true;
        }

        private static bool IsNoise(string name, string id)
        {
            string lid = id.ToLowerInvariant();
            string lname = name.ToLowerInvariant();

            // Web links and web documents
            if (lid.StartsWith("http://") || lid.StartsWith("https://")) return true;
            if (lid.EndsWith(".url") || lid.EndsWith(".htm") || lid.EndsWith(".html")) return true;

            // Documentation, release notes & manuals
            if (lid.EndsWith(".txt") || lid.EndsWith(".chm") || lid.EndsWith(".pdf")) return true;

            // Management console snap-ins (Services, Event Viewer, etc.)
            if (lid.EndsWith(".msc")) return true;

            // Uninstallers
            if (lid.Contains("unins000") || lid.EndsWith("uninstall.exe")
                || lname.StartsWith("uninstall ") || lname.StartsWith("desinstalar "))
                return true;

            // Internal Windows Run dialog
            if (lid == "microsoft.windows.shell.rundialog") return true;

            return false;
        }

        /// <summary>
        /// Resolves an app's icon at the requested size. Prefers the shell image
        /// factory (correct for UWP and most Win32 apps); if the shell renders the
        /// generic blank-document placeholder — some Squirrel/Electron installs
        /// (Obsidian, Brave) register an icon location the shell can't resolve — it
        /// pulls the real icon straight from the target .exe's PE resources instead.
        /// Returns null only if nothing can be resolved.
        /// </summary>
        public static Bitmap? GetIcon(string launchId, int size)
        {
            Bitmap? shell = GetShellImage("shell:AppsFolder\\" + launchId, size);
            bool blank = shell != null && IsBlankPage(shell);
            if (shell == null || blank || IsGenericPlaceholder(shell) || (IsPaddedTile(shell) && !LaunchesWithArguments(launchId)))
            {
                Bitmap? better = GetIconFromTargetExe(launchId, size);
                if (better == null && blank)
                    better = GetIconOfTheAppItself(launchId, size) ?? GetIconOfTheLink(launchId, size,
                        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
                if (better != null) { shell?.Dispose(); return better; }
            }
            return shell;
        }

        /// <summary>
        /// The icon a game's link names. Steam puts each game in the Start menu as a .url file
        /// that says where its icon is, and Windows can still answer with the blank page for
        /// the entry (measured: Counter-Strike 2 and GeoGuessr, with both .ico files in place).
        /// </summary>
        internal static Bitmap? GetIconOfTheLink(string launchId, int size, params string[] folders)
        {
            if (!launchId.Contains("://")) return null;
            var everywhere = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder)) continue;
                foreach (string link in Directory.EnumerateFiles(folder, "*.url", everywhere))
                {
                    try
                    {
                        string[] lines = File.ReadAllLines(link);
                        string ValueOf(string key) => Array.Find(lines, l => l.StartsWith(key, StringComparison.OrdinalIgnoreCase))?.Substring(key.Length) ?? "";
                        if (!string.Equals(ValueOf("URL="), launchId, StringComparison.OrdinalIgnoreCase)) continue;
                        Bitmap? icon = IconFromFile(ValueOf("IconFile="), size);
                        if (icon != null) return icon;
                    }
                    catch { /* a link that cannot be read: on to the next one */ }
                }
            }
            return null;
        }

        /// <summary>
        /// The icon of a Store app that Windows answers for with a blank page. Its id names
        /// two entries of the list when there is a shortcut to it in the Start menu, and asking
        /// by the id gives the shortcut's: this asks the app's own entry.
        /// </summary>
        private static Bitmap? GetIconOfTheAppItself(string launchId, int size)
        {
            if (!launchId.Contains('!')) return null;
            Bitmap? found = null;
            var sta = new Thread(() =>
            {
                try
                {
                    Guid itemIid = IID_IShellItem;
                    SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, in itemIid, out object appsObj);
                    var apps = (IShellItem)appsObj;
                    Guid bhid = BHID_EnumItems, enumIid = IID_IEnumShellItems;
                    apps.BindToHandler(IntPtr.Zero, in bhid, in enumIid, out object enumObj);
                    var e = (IEnumShellItems)enumObj;
                    while (found == null && e.Next(1, out IShellItem item, out uint fetched) == 0 && fetched == 1)
                    {
                        try
                        {
                            item.GetDisplayName(SIGDN.PARENTRELATIVEPARSING, out string id);
                            if (!string.Equals(id, launchId, StringComparison.OrdinalIgnoreCase) || PointsAt(item, id)) continue;
                            Bitmap? own = ImageOf((IShellItemImageFactory)item, size);
                            if (own != null && IsBlankPage(own)) own.Dispose();
                            else found = own;
                        }
                        catch { /* on to the next one */ }
                        finally { if (item != null) Marshal.ReleaseComObject(item); }
                    }
                    Marshal.ReleaseComObject(e);
                    Marshal.ReleaseComObject(apps);
                }
                catch { /* the blank page is what there is */ }
            }) { IsBackground = true };
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start();
            sta.Join();
            return found;
        }

        // The shell's image pipeline for a single parsing name (AppsFolder id or path).
        private static Bitmap? GetShellImage(string parsingName, int size)
        {
            try
            {
                Guid iid = IID_IShellItemImageFactory;
                SHCreateItemFromParsingName(parsingName, IntPtr.Zero, in iid, out object obj);
                var factory = (IShellItemImageFactory)obj;
                try { return ImageOf(factory, size); }
                finally { Marshal.ReleaseComObject(factory); }
            }
            catch { return null; }
        }

        private static Bitmap? ImageOf(IShellItemImageFactory factory, int size)
        {
            IntPtr hbitmap = IntPtr.Zero;
            try
            {
                int hr = factory.GetImage(new SIZE(size, size), SIIGBF_BIGGERSIZEOK, out hbitmap);
                return hr != 0 || hbitmap == IntPtr.Zero ? null : BitmapFromHBitmap(hbitmap);
            }
            finally { if (hbitmap != IntPtr.Zero) DeleteObject(hbitmap); }
        }

        /// <summary>
        /// Whether an icon is the white page with a folded corner that Windows 11 gives for
        /// what it has no icon of, or not yet: a game Steam has just installed is given it for
        /// a while. A tall sheet, white all over but for a thin grey line, on nothing.
        /// </summary>
        internal static bool IsBlankPage(Image icon)
        {
            try
            {
                const int side = 64;
                using var s = new Bitmap(icon, side, side);
                int opaque = 0, white = 0, minX = side, maxX = -1, minY = side, maxY = -1;
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                    {
                        Color c = s.GetPixel(x, y);
                        if (c.A <= 128) continue;
                        opaque++;
                        if (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 12) return false;
                        if (c.R > 235) white++;
                        minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                        minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    }
                if (opaque == 0 || white < opaque * 0.8) return false;
                double tall = (maxY - minY + 1.0) / (maxX - minX + 1);
                // Its corner is cut: nothing at the top right, something at the other three.
                bool At(int x, int y) => s.GetPixel(x, y).A > 128;
                return tall is > 1.15 and < 1.6
                       && !At(maxX - 1, minY + 1) && At(minX + 1, minY + 1) && At(minX + 1, maxY - 1) && At(maxX - 1, maxY - 1);
            }
            catch { return false; }
        }

        // The shell's generic blank-document placeholder is a small, fully-desaturated
        // glyph on a mostly-transparent canvas: it covers very little of the icon and
        // has no colour at all. Real app icons are either colourful or fill most of the
        // canvas, so this two-signal check cleanly separates them (measured across a
        // range of apps: broken shells ~7% opaque / 0% colour; real ones 50-80% opaque).
        // It's also safe by construction — the fallback only *replaces* the icon when it
        // actually extracts one from the .exe, so a rare misflag can't blank an icon.
        private static bool IsGenericPlaceholder(Bitmap icon)
        {
            try
            {
                using var s = new Bitmap(icon, 48, 48);
                int opaque = 0, colorful = 0;
                for (int y = 0; y < 48; y++)
                    for (int x = 0; x < 48; x++)
                    {
                        Color c = s.GetPixel(x, y);
                        if (c.A <= 32) continue;
                        opaque++;
                        int mx = Math.Max(c.R, Math.Max(c.G, c.B));
                        int mn = Math.Min(c.R, Math.Min(c.G, c.B));
                        if (mx - mn > 24) colorful++;
                    }
                if (opaque == 0) return false; // fully transparent: leave it alone
                double opaqueFrac = opaque / (48.0 * 48.0);
                double colorfulFrac = (double)colorful / opaque;
                return opaqueFrac < 0.22 && colorfulFrac < 0.03;
            }
            catch { return false; }
        }

        // The shell centres a small icon instead of scaling one up when the app has no
        // image at the requested size, leaving a tiny logo in a big (often faintly-plated)
        // canvas. A real icon's solid content fills most of it. Measured across apps: the
        // padded case is 0.04 of the canvas, the lowest real icon 0.53 (9-app sample), so
        // 0.30 separates them cleanly. Safe by construction: GetIcon only replaces the
        // shell image when the .exe fallback actually yields one.
        internal static bool IsPaddedTile(Bitmap icon)
        {
            try
            {
                int w = icon.Width, h = icon.Height;
                if (w == 0 || h == 0) return false;
                int minX = w, minY = h, maxX = -1, maxY = -1;

                BitmapData data = icon.LockBits(new Rectangle(0, 0, w, h),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int stride = data.Stride;
                    byte[] bytes = new byte[stride * h];
                    Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                            if (bytes[y * stride + x * 4 + 3] > 200)
                            {
                                if (x < minX) minX = x;
                                if (x > maxX) maxX = x;
                                if (y < minY) minY = y;
                                if (y > maxY) maxY = y;
                            }
                }
                finally { icon.UnlockBits(data); }

                if (maxX < minX || maxY < minY) return false; // nothing solid
                double area = (double)(maxX - minX + 1) * (maxY - minY + 1);
                return area / ((double)w * h) < 0.30;
            }
            catch { return false; }
        }

        // The padded tile still holds the real logo, just small and centred. When
        // there is no source to re-resolve it from (UWP, .lnk, shell-only items),
        // cropping to the solid box makes the logo fill its slot instead of
        // floating on a plate. The result is square: the editor saves a folder
        // group's icon through a resize that ignores aspect, so a wide or tall
        // crop would be squashed there (it is letterboxed instead).
        internal static Bitmap? CropToSolidContent(Bitmap icon, int margin = 2)
        {
            try
            {
                Rectangle? box = SolidBounds(icon);
                if (box is null) return null;

                int left = Math.Max(0, box.Value.X - margin);
                int top = Math.Max(0, box.Value.Y - margin);
                int right = Math.Min(icon.Width - 1, box.Value.Right - 1 + margin);
                int bottom = Math.Min(icon.Height - 1, box.Value.Bottom - 1 + margin);
                Bitmap tight = icon.Clone(new Rectangle(left, top, right - left + 1, bottom - top + 1),
                    PixelFormat.Format32bppArgb);

                int side = Math.Max(tight.Width, tight.Height);
                if (tight.Width == side && tight.Height == side) return tight;
                try
                {
                    var square = new Bitmap(side, side, PixelFormat.Format32bppArgb);
                    using var g = Graphics.FromImage(square);
                    g.DrawImageUnscaled(tight, (side - tight.Width) / 2, (side - tight.Height) / 2);
                    return square;
                }
                finally { tight.Dispose(); }
            }
            catch { return null; }
        }

        // Whether the icon has any solid pixel; a mask-only resource has none.
        internal static bool HasSolidContent(Bitmap icon)
        {
            try { return SolidBounds(icon) != null; }
            catch { return false; }
        }

        private static Rectangle? SolidBounds(Bitmap icon)
        {
            int w = icon.Width, h = icon.Height;
            if (w == 0 || h == 0) return null;
            int minX = w, minY = h, maxX = -1, maxY = -1;

            BitmapData data = icon.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] bytes = new byte[stride * h];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (bytes[y * stride + x * 4 + 3] > 200)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
            }
            finally { icon.UnlockBits(data); }

            if (maxX < minX || maxY < minY) return null;
            return new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        // Whether the entry hands its .exe arguments. Then the .exe is a host that starts
        // something else, and its icon is the host's: every Linux app of WSL starts
        // through wslg.exe ("-d <distro> -- <app>") and would turn into the same penguin.
        // Their small icon stays, as before; an app's own .exe takes no arguments.
        private static bool LaunchesWithArguments(string launchId)
        {
            try
            {
                Guid iid = IID_IShellItem2;
                SHCreateItemFromParsingName("shell:AppsFolder\\" + launchId, IntPtr.Zero, in iid, out object obj);
                var item = (IShellItem2)obj;
                PROPERTYKEY key = PKEY_Link_Arguments;
                int hr = item.GetString(in key, out string val);
                Marshal.ReleaseComObject(item);
                return hr == 0 && !string.IsNullOrWhiteSpace(val);
            }
            catch { return false; }
        }

        // Extracts a file's embedded icon from its PE resources at the requested
        // size, or the nearest size it carries. Null when there is nothing to
        // extract, so callers can fall back to another source.
        internal static Bitmap? IconFromFile(string path, int size)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            foreach (int s in new[] { size, 256, 48, 32 })
            {
                Bitmap? bmp = IconFromPE(path, s);
                if (bmp != null) return bmp;
            }
            return null;
        }

        // Resolves the app's target .exe (via the AppsFolder property store) and
        // extracts its embedded icon from the PE resources. Returns null for UWP
        // apps (no .exe target) and anything we can't extract.
        private static Bitmap? GetIconFromTargetExe(string launchId, int size)
        {
            string? exe = ResolveTargetPath(launchId);
            return string.IsNullOrEmpty(exe) ? null : IconFromFile(exe, size);
        }

        /// <summary>
        /// What a desktop app from the app list starts from when it needs arguments
        /// or an administrator start: the Start menu shortcut it comes from, so
        /// Windows still applies that shortcut's own arguments, folder and taskbar
        /// identity and adds the extra arguments after them (measured), or else its
        /// .exe. Null for Store apps and for web or game links, which only open
        /// through Windows and take neither.
        /// </summary>
        public static string DesktopLaunchPath(string launchId)
        {
            if (string.IsNullOrWhiteSpace(launchId)) return null;
            string exe = ResolveTargetPath(launchId);
            if (exe == null) return null;

            string lnk = ShellLink.ReadIdListPath("shell:AppsFolder\\" + launchId,
                ShellLink.PROPERTYKEY.AppUserModel_BestShortcut);
            if (lnk != null && lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(lnk))
                return lnk;
            return File.Exists(exe) ? exe : null;
        }

        // The path an AppsFolder entry launches (PKEY_Link_TargetParsingPath), if it
        // is a plain executable. Null for UWP/packaged apps and non-.exe targets.
        // Also resolves KnownFolder GUID-prefixed IDs (e.g. {6D809377...}\app\app.exe)
        // to their full filesystem path.
        private static string? ResolveTargetPath(string launchId)
        {
            if (string.IsNullOrWhiteSpace(launchId)) return null;

            // KnownFolder path prefix check (e.g. {6D809377-6AF0-444B-8957-A3773F02200E}\app\app.exe)
            if (launchId.Length > 38 && launchId[0] == '{' && launchId[37] == '}' && launchId[38] == '\\')
            {
                if (Guid.TryParse(launchId.AsSpan(1, 36), out Guid kfId))
                {
                    string? basePath = GetKnownFolderPath(kfId);
                    if (basePath != null)
                    {
                        string full = Path.Combine(basePath, launchId.Substring(39));
                        if (File.Exists(full)) return full;
                    }
                }
            }

            try
            {
                Guid iid = IID_IShellItem2;
                SHCreateItemFromParsingName("shell:AppsFolder\\" + launchId, IntPtr.Zero, in iid, out object obj);
                var item = (IShellItem2)obj;
                PROPERTYKEY key = PKEY_Link_TargetParsingPath;
                int hr = item.GetString(in key, out string val);
                Marshal.ReleaseComObject(item);
                if (hr == 0 && !string.IsNullOrWhiteSpace(val)
                    && val.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return val;
                return null;
            }
            catch { return null; }
        }

        private static Bitmap? IconFromPE(string path, int size)
        {
            IntPtr[] h = { IntPtr.Zero };
            try
            {
                int n = PrivateExtractIcons(path, 0, size, size, h, null, 1, 0);
                if (n <= 0 || h[0] == IntPtr.Zero) return null;
                using var icon = Icon.FromHandle(h[0]);
                using var raw = icon.ToBitmap();
                return new Bitmap(raw); // owns its pixels, detached from the HICON
            }
            catch { return null; }
            finally { if (h[0] != IntPtr.Zero) DestroyIcon(h[0]); }
        }

        // Image.FromHbitmap drops the alpha (black background), so the pixels have to
        // be read out by hand. Reading them straight out of the DIB is not enough: the
        // shell stores the rows either way round and its DIB header does not reliably
        // say which — measured on Windows 11, a 96px icon reads "bottom-up" and is one,
        // a 256px icon reads "bottom-up" and isn't, which left every large icon (and
        // every icon in the app picker) upside down.
        //
        // GetDIBits sidesteps the guesswork: a negative biHeight asks GDI for the rows
        // top-down, and GDI knows how the bitmap is actually stored. It also hands back
        // straight, non-premultiplied alpha — hence Format32bppArgb; reading those bytes
        // as premultiplied left a bright fringe around soft edges.
        internal static Bitmap? BitmapFromHBitmap(IntPtr hbitmap)
        {
            BITMAP bm = default;
            if (GetObject(hbitmap, Marshal.SizeOf<BITMAP>(), ref bm) == 0) return null;
            if (bm.bmWidth <= 0 || bm.bmHeight <= 0) return null;

            // Non-32bpp: no usable alpha to preserve, and GDI+ handles the row order.
            if (bm.bmBitsPixel != 32)
            {
                using var opaque = Image.FromHbitmap(hbitmap);
                return new Bitmap(opaque);
            }

            var bmp = new Bitmap(bm.bmWidth, bm.bmHeight, PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, bm.bmWidth, bm.bmHeight);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            bool copied;
            try
            {
                var bmi = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = bm.bmWidth,
                    biHeight = -bm.bmHeight, // negative: top row first
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,       // BI_RGB
                };
                IntPtr hdc = GetDC(IntPtr.Zero);
                try
                {
                    copied = GetDIBits(hdc, hbitmap, 0, (uint)bm.bmHeight, data.Scan0, ref bmi, 0) != 0;
                }
                finally { ReleaseDC(IntPtr.Zero, hdc); }
            }
            finally { bmp.UnlockBits(data); }

            if (!copied) { bmp.Dispose(); return null; }
            return bmp;
        }
    }
}
