using System;
using System.IO;
using Commander.Core;
using IOLib;
using ZipLib;

namespace Commander.CommanderIO
{
    // A row inside an archive (read-only). FullName is a virtual path, not a file on disk.
    public class ArchiveEntryStructure : IMetadataFileStructure
    {
        private ArchiveEntryStructure()
        {
            MetaData = new MetaData();
        }

        public ArchiveEntryStructure(string archive, ArchiveItem item) : this()
        {
            ArchiveFile = archive;
            Item = item;
            Name = item.Path.Substring(item.Path.LastIndexOf('/') + 1);
            FullName = Path.Combine(archive, item.Path.Replace('/', Path.DirectorySeparatorChar));
            Ext = Path.GetExtension(Name);
            CreationTime = LastAccessTime = LastModifyTime = item.Modified;
            IsDirectory = item.IsDirectory;
            Size = item.Size;
            Attributes = item.IsDirectory ? FileAttributes.Directory : FileAttributes.Normal;
        }

        public static ArchiveEntryStructure Parent(string path) => new ArchiveEntryStructure
        {
            Name = "..",
            FullName = path,
            Ext = string.Empty,
            IsDirectory = true,
            Attributes = FileAttributes.Directory,
        };

        public string ArchiveFile { get; }
        // Null for "..".
        public ArchiveItem Item { get; }

        public string Name { get; private set; }
        public string FullName { get; private set; }
        public string Ext { get; private set; }
        public DateTime CreationTime { get; private set; }
        public DateTime LastAccessTime { get; private set; }
        public DateTime LastModifyTime { get; private set; }
        public bool IsDirectory { get; private set; }
        public long Size { get; private set; }
        public bool IsReadOnly => true;
        public FileAttributes Attributes { get; set; }
        public FileType Type => Item == null ? FileType.Special : FileType.Normal;
        public MetaData MetaData { get; set; }

        public void Delete() => throw new NotSupportedException(ArchivePath.NotAvailable);
        public void Rename(string newName) => throw new NotSupportedException(ArchivePath.NotAvailable);

        public bool IsSelected() => MetaData.IsSelected;

        public void SelectFile()
        {
            if (Item != null)
                MetaData.IsSelected = !MetaData.IsSelected;
        }

        public void PermanentSelect()
        {
            if (Item != null)
                MetaData.IsSelected = true;
        }

        public void SetColor(string color) => MetaData.Color = color;
    }
}
