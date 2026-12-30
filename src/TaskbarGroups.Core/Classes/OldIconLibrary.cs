#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// The icons of a 16-bit library. Many .icl files are still of that kind, from the days
    /// of Windows 3, and Windows itself no longer looks inside them: it says they hold no
    /// icons (measured on Windows 11). The newer ones are ordinary libraries.
    /// </summary>
    internal static class OldIconLibrary
    {
        private const int Icon = 3, Group = 14, Entry = 14;
        private const long Largest = 64 * 1024 * 1024;

        /// <summary>How many icons it holds; 0 for what is not one of these libraries.</summary>
        public static int Count(string path)
        {
            try { return Read(path) is { } library ? library.Groups.Count : 0; }
            catch { return 0; }
        }

        /// <summary>One of its icons, from the picture closest to <paramref name="size"/> pixels, or null.</summary>
        public static Bitmap? Extract(string path, int index, int size)
        {
            try
            {
                if (Read(path) is not { } library || index < 0 || index >= library.Groups.Count) return null;
                using var file = new MemoryStream(AsIcon(library.Data, library.Groups[index], library.Icons));
                using var icon = new Icon(file, size, size);
                return icon.ToBitmap();
            }
            catch { return null; }
        }

        private static (byte[] Data, List<Range> Groups, Dictionary<int, Range> Icons)? Read(string path)
        {
            if (new FileInfo(path) is not { Exists: true, Length: > 0x40 and < Largest }) return null;
            byte[] data = File.ReadAllBytes(path);
            int header = Word(data, 0x3C) | Word(data, 0x3E) << 16;
            if (Word(data, 0) != 0x5A4D || header < 0x40 || Word(data, header) != 0x454E) return null; // "MZ", "NE"

            // The table of what is inside: a run of entries for each kind, until a kind of 0.
            int at = header + Word(data, header + 0x24);
            int shift = Word(data, at);
            if (shift > 16) return null;
            at += 2;
            var groups = new List<Range>();
            var icons = new Dictionary<int, Range>();
            for (int kind; (kind = Word(data, at)) != 0;)
            {
                int count = Word(data, at + 2);
                at += 8;
                for (int i = 0; i < count; i++, at += 12)
                {
                    long start = (long)Word(data, at) << shift, length = (long)Word(data, at + 2) << shift;
                    if (start + length > data.Length) length = data.Length - start;
                    if (length <= 0) continue;
                    var place = new Range((int)start, (int)(start + length));
                    if (kind == (0x8000 | Group)) groups.Add(place);
                    else if (kind == (0x8000 | Icon)) icons[Word(data, at + 6) & 0x7FFF] = place;
                }
            }
            return (data, groups, icons);
        }

        // An .ico file has the same list of pictures as the library, but it says where each
        // one starts in the file and not its number.
        private static byte[] AsIcon(byte[] data, Range group, Dictionary<int, Range> icons)
        {
            int list = group.Start.Value, count = Word(data, list + 4);
            var pictures = new List<(int Entry, Range Place)>();
            for (int i = 0; i < count; i++)
            {
                int entry = list + 6 + i * Entry;
                if (icons.TryGetValue(Word(data, entry + 12), out Range place)) pictures.Add((entry, place));
            }

            using var file = new MemoryStream();
            using var w = new BinaryWriter(file);
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)pictures.Count);
            int start = 6 + 16 * pictures.Count;
            foreach (var (entry, place) in pictures)
            {
                int length = place.End.Value - place.Start.Value;
                w.Write(data, entry, 8);
                w.Write(length); w.Write(start);
                start += length;
            }
            foreach (var (_, place) in pictures) w.Write(data, place.Start.Value, place.End.Value - place.Start.Value);
            return file.ToArray();
        }

        // Past the end of the file it throws, and the file is taken for one with no icons.
        private static int Word(byte[] data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
    }
}
