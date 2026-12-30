using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Commander.CommanderIO;
using ZipLib;

namespace Commander.Core
{
    // A panel location inside an archive: "<archive file>/<inner folder>". A real directory always wins.
    public static class ArchivePath
    {
        public const string NotAvailable = "Not available inside an archive";

        private const int MaxCached = 4;
        private static readonly Dictionary<(string, long, DateTime), List<ArchiveItem>> Cache = new();

        public static bool Is(string path) => TryParse(path, out _, out _);

        // inner is '/' separated and empty at the archive root.
        public static bool TryParse(string path, out string archive, out string inner)
        {
            archive = inner = null;
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path))
                return false;
            var parts = new List<string>();
            for (var current = Path.TrimEndingDirectorySeparator(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            {
                if (Directory.Exists(current))
                    return false;
                if (File.Exists(current))
                {
                    if (!ArchiveReader.HasArchiveExtension(current))
                        return false;
                    archive = current;
                    inner = string.Join("/", parts);
                    return true;
                }
                parts.Insert(0, Path.GetFileName(current));
            }
            return false;
        }

        // The content of one folder, ".." first; null when the archive has no such folder. Reads the archive, so call off the UI thread.
        public static List<IMetadataFileStructure> List(string path)
        {
            if (!TryParse(path, out var archive, out var inner))
                return null;
            var items = Items(archive);
            if (inner.Length > 0 && !items.Any(i => i.IsDirectory && i.Path == inner))
                return null;
            var folder = Path.TrimEndingDirectorySeparator(path);
            var list = new List<IMetadataFileStructure> { ArchiveEntryStructure.Parent(Path.GetDirectoryName(folder)) };
            list.AddRange(items.Where(i => Folder(i.Path) == inner).Select(i => new ArchiveEntryStructure(archive, i)));
            return list;
        }

        private static string Folder(string entryPath)
        {
            var slash = entryPath.LastIndexOf('/');
            return slash < 0 ? string.Empty : entryPath.Substring(0, slash);
        }

        // Cached by path, size and time, so walking a big tar.gz unpacks it once.
        private static List<ArchiveItem> Items(string archive)
        {
            var info = new FileInfo(archive);
            var key = (info.FullName, info.Length, info.LastWriteTimeUtc);
            lock (Cache)
                if (Cache.TryGetValue(key, out var cached))
                    return cached;
            var items = ArchiveReader.List(archive);
            lock (Cache)
            {
                if (Cache.Count >= MaxCached)
                    Cache.Clear();
                Cache[key] = items;
            }
            return items;
        }
    }
}
