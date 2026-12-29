using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace ZipLib
{
    // One file or folder in an archive. Path is relative, '/' separated and never leaves the archive root.
    public record ArchiveItem(string Path, long Size, DateTime Modified, bool IsDirectory);

    public class ArchivePasswordException : Exception
    {
        public ArchivePasswordException() : base("The archive is encrypted") { }
    }

    // Read-only access for browsing. The archive file is only open while a method runs.
    public static class ArchiveReader
    {
        private static readonly string[] TarExtensions = { ".tar", ".tar.gz", ".tgz", ".tar.bz2", ".tbz2" };
        private static readonly string[] Extensions = TarExtensions.Concat(new[] { ".zip", ".7z", ".rar" }).ToArray();

        public static bool HasArchiveExtension(string path) => Ends(path, Extensions);

        private static bool Ends(string path, string[] extensions) =>
            extensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

        // Null for names that are empty, rooted, contain ".." or a drive letter.
        public static string Normalize(string key)
        {
            if (string.IsNullOrEmpty(key))
                return null;
            key = key.Replace('\\', '/');
            if (key.StartsWith('/'))
                return null;
            var parts = key.Split('/').Where(p => p.Length > 0 && p != ".").ToList();
            if (parts.Count == 0 || parts.Any(p => p == ".." || (p.Length >= 2 && p[1] == ':' && char.IsAsciiLetter(p[0]))))
                return null;
            return string.Join("/", parts);
        }

        // All entries, with folders the archive does not store added.
        public static List<ArchiveItem> List(string archivePath)
        {
            var items = new Dictionary<string, ArchiveItem>(StringComparer.Ordinal);
            Walk(archivePath, (entry, _) =>
            {
                var path = Normalize(entry.Key);
                if (path == null)
                    return;
                if (!items.TryGetValue(path, out var known) || !known.IsDirectory)
                    items[path] = new ArchiveItem(path, entry.IsDirectory ? 0 : entry.Size, entry.LastModifiedTime ?? DateTime.MinValue, entry.IsDirectory);
                for (int slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/'))
                {
                    path = path.Substring(0, slash);
                    if (items.TryGetValue(path, out var parent) && parent.IsDirectory)
                        break;
                    items[path] = new ArchiveItem(path, 0, DateTime.MinValue, true);
                }
            });
            return items.Values.ToList();
        }

        // Writes the chosen entries (folders with their contents) into dir, each under its own name.
        // onChunk(name, written, size) may throw to cancel. Links are never created; their names are returned.
        public static List<string> Extract(string archivePath, IReadOnlyCollection<ArchiveItem> chosen, string dir, Action<string, long, long> onChunk = null)
        {
            var links = new List<string>();
            var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(root);
            string Target(string relative)
            {
                var target = Path.GetFullPath(Path.Combine(root, relative));
                if (!target.StartsWith(root, StringComparison.Ordinal))
                    throw new IOException("Entry leaves the target folder: " + relative);
                return target;
            }

            foreach (var folder in chosen.Where(c => c.IsDirectory))
                Directory.CreateDirectory(Target(folder.Path.Substring(folder.Path.LastIndexOf('/') + 1)));

            var buffer = new byte[1024 * 1024];
            Walk(archivePath, (entry, open) =>
            {
                var path = Normalize(entry.Key);
                var choice = path == null ? null : chosen.FirstOrDefault(c => path == c.Path || (c.IsDirectory && path.StartsWith(c.Path + "/", StringComparison.Ordinal)));
                if (choice == null)
                    return;
                var relative = path.Substring(choice.Path.LastIndexOf('/') + 1);
                if (entry.IsDirectory)
                {
                    Directory.CreateDirectory(Target(relative));
                    return;
                }
                if (!string.IsNullOrEmpty(entry.LinkTarget))
                {
                    links.Add(path);
                    return;
                }
                if (entry.IsEncrypted)
                    throw new ArchivePasswordException();
                var target = Target(relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var input = open())
                using (var output = File.Create(target))
                {
                    long written = 0;
                    int read;
                    onChunk?.Invoke(path, 0, entry.Size);
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        written += read;
                        onChunk?.Invoke(path, written, entry.Size);
                    }
                }
                if (entry.LastModifiedTime is DateTime time && time.Year > 1601)
                    File.SetLastWriteTime(target, time);
            });
            return links;
        }

        private static void Walk(string archivePath, Action<IEntry, Func<Stream>> visit)
        {
            using var stream = File.OpenRead(archivePath);
            // The streaming reader also unpacks the tar inside .tar.gz / .tar.bz2.
            if (Ends(archivePath, TarExtensions))
            {
                using var tar = ReaderFactory.OpenReader(stream, new ReaderOptions());
                Read(tar, visit);
                return;
            }
            using var archive = ArchiveFactory.OpenArchive(stream, new ReaderOptions());
            // Solid archives (7z, some rar) must be read in order, or every entry is unpacked from the start again.
            if (archive.Type == ArchiveType.SevenZip || archive.IsSolid)
            {
                using var reader = archive.ExtractAllEntries();
                Read(reader, visit);
                return;
            }
            foreach (var entry in archive.Entries)
                visit(entry, entry.OpenEntryStream);
        }

        private static void Read(IReader reader, Action<IEntry, Func<Stream>> visit)
        {
            while (reader.MoveToNextEntry())
                visit(reader.Entry, reader.OpenEntryStream);
        }
    }
}
