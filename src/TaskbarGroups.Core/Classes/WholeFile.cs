#nullable enable

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml.Serialization;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// Saves a file whole or not at all. Written in its place, one that is cut short, by a full
    /// disk or by the panel or the PC going off just then, is left empty, and a group with it.
    /// The app, the panel and the program by the clock save the same files, one at a time.
    /// </summary>
    public static class WholeFile
    {
        public static void WriteXml(string path, object what)
        {
            using var content = new MemoryStream();
            new XmlSerializer(what.GetType()).Serialize(content, what);
            Write(path, content.ToArray());
        }

        /// <summary>Throws an <see cref="IOException"/> if it cannot, and leaves what there was.</summary>
        public static void Write(string path, byte[] content)
        {
            string fresh = path + ".new";
            using IDisposable _ = Hold(path);
            try
            {
                using (var file = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    file.Write(content);
                    file.Flush(flushToDisk: true);
                }
                // Whoever is reading it lets go in a moment.
                for (int tries = 0; ; tries++)
                {
                    try { File.Move(fresh, path, overwrite: true); return; }
                    catch (Exception e) when (tries < 5 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(30); }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(fresh); } catch { /* written over the next time */ }
                if (e is IOException) throw;
                throw new IOException(e.Message, e);
            }
        }

        /// <summary>
        /// Keeps the others from saving this file until it is let go, on the same thread: for
        /// whoever reads it, changes something and saves it again. Two seconds at most.
        /// </summary>
        public static IDisposable Hold(string path) => new Held(path);

        private sealed class Held : IDisposable
        {
            private readonly Mutex? _mutex;
            private readonly bool _mine;

            public Held(string path)
            {
                try
                {
                    byte[] name = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()));
                    _mutex = new Mutex(false, @"Local\TaskbarGroupsFluent-" + Convert.ToHexString(name, 0, 12));
                    _mine = _mutex.WaitOne(2000);
                }
                catch (AbandonedMutexException) { _mine = true; }
                // One made by a copy run as administrator is out of reach. It is saved all the same.
                catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException) { }
            }

            public void Dispose()
            {
                if (_mine) _mutex!.ReleaseMutex();
                _mutex?.Dispose();
            }
        }
    }
}
