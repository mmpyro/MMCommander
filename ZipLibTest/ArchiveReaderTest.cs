using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using ZipLib;

namespace ZipLibTest
{
    [TestFixture]
    public class ArchiveReaderTest
    {
        // bsdtar --format 7zip: dir/, dir/a.txt ("one"), b.txt ("two").
        private const string SevenZip =
            "N3q8ryccAAMFHZx7lAAAAAAAAAAiAAAAAAAAAPVG8qUAN5uI1KrpaZo8Ov/9ocAAAACBMweuD87ysgwHyEOAg4Fb/6x2z3g/Dlvd8045N8NYnelZyYc1I25VpBv0JOPjaL/2LiOdqSEEU1J8w3zuG6iI+/QN5dtKZl5En1ubJdCfK0zKm09xp9Us/oKpgXupcG0efBpoogFpB4Yqmt50pv/7U2+gCUK8v9WPDIMv///BDEAAFwYQAQmAhAAHCwEAASMDAQEFXQAAgAAMgMEKAWLkTyAAAA==";

        private string _root;

        [SetUp]
        public void Before() => _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mmc-reader-" + Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void After() => Directory.Delete(_root, true);

        private string Zip(params (string Name, string Text)[] entries)
        {
            var path = Path.Combine(_root, "t.zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, text) in entries)
            {
                var entry = zip.CreateEntry(name);
                if (name.EndsWith('/'))
                    continue;
                using var writer = new StreamWriter(entry.Open());
                writer.Write(text);
            }
            return path;
        }

        private string[] Extract(string archive, string target, params string[] chosen)
        {
            var items = ArchiveReader.List(archive);
            ArchiveReader.Extract(archive, chosen.Select(c => items.Single(i => i.Path == c)).ToList(), target);
            return Directory.EnumerateFileSystemEntries(target, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(target, p).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        [TestCase("a/b.txt", "a/b.txt")]
        [TestCase("./a//b", "a/b")]
        [TestCase("a\\b", "a/b")]
        [TestCase("../x", null)]
        [TestCase("a/../../x", null)]
        [TestCase("/etc/x", null)]
        [TestCase("C:/x", null)]
        [TestCase("a/C:x", null)]
        [TestCase("", null)]
        public void Normalize(string key, string expected) => Assert.That(ArchiveReader.Normalize(key), Is.EqualTo(expected));

        [Test]
        public void List_AddsMissingFolders_AndDropsUnsafeNames()
        {
            var zip = Zip(("a/b/c.txt", "abc"), ("../evil.txt", "x"), ("/abs.txt", "x"), ("empty/", ""));

            var items = ArchiveReader.List(zip);

            Assert.That(items.Select(i => i.Path), Is.EquivalentTo(new[] { "a", "a/b", "a/b/c.txt", "empty" }));
            Assert.That(items.Where(i => i.IsDirectory).Select(i => i.Path), Is.EquivalentTo(new[] { "a", "a/b", "empty" }));
            Assert.That(items.Single(i => i.Path == "a/b/c.txt").Size, Is.EqualTo(3));
        }

        [Test]
        public void Extract_Folder_KeepsContentsUnderItsName_AndNothingElse()
        {
            var zip = Zip(("a/b/c.txt", "abc"), ("a/d.txt", "d"), ("ab.txt", "no"), ("../evil.txt", "x"));
            var target = Path.Combine(_root, "out");

            Assert.That(Extract(zip, target, "a/b"), Is.EqualTo(new[] { "b", "b/c.txt" }));
            Assert.That(File.Exists(Path.Combine(_root, "evil.txt")), Is.False);
        }

        [TestCase("t.tar")]
        [TestCase("t.tar.gz")]
        public void Tar_ListsAndExtracts_WithoutCreatingLinks(string name)
        {
            var path = Path.Combine(_root, name);
            using (var file = File.Create(path))
            using (var stream = name.EndsWith(".gz") ? new GZipStream(file, CompressionMode.Compress) : (Stream)file)
            using (var tar = new TarWriter(stream))
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "dir/a.txt") { DataStream = new MemoryStream(new byte[] { 1, 2 }) });
                tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "dir/link") { LinkName = "/etc/passwd" });
            }

            var items = ArchiveReader.List(path);
            var target = Path.Combine(_root, "out");
            var links = ArchiveReader.Extract(path, items.Where(i => i.Path == "dir").ToList(), target);

            Assert.That(links, Is.EqualTo(new[] { "dir/link" }));
            Assert.That(Directory.GetFileSystemEntries(Path.Combine(target, "dir")).Select(Path.GetFileName), Is.EqualTo(new[] { "a.txt" }));
        }

        [Test]
        public void SevenZip_ListsAndExtracts()
        {
            var path = Path.Combine(_root, "t.7z");
            File.WriteAllBytes(path, Convert.FromBase64String(SevenZip));
            var target = Path.Combine(_root, "out");

            Assert.That(Extract(path, target, "dir", "b.txt"), Is.EqualTo(new[] { "b.txt", "dir", "dir/a.txt" }));
            Assert.That(File.ReadAllText(Path.Combine(target, "dir", "a.txt")), Is.EqualTo("one"));
        }

        [TestCase("bad.zip")]
        [TestCase("bad.tar")]
        [TestCase("bad.tar.gz")]
        [TestCase("bad.7z")]
        [TestCase("bad.rar")]
        public void DamagedArchive_Throws(string name)
        {
            var path = Path.Combine(_root, name);
            File.WriteAllText(path, string.Concat(Enumerable.Repeat("this is not an archive ", 100)));
            Assert.That(() => ArchiveReader.List(path), Throws.Exception);
        }

        [Test]
        public void EncryptedZip_Lists_ButDoesNotExtract()
        {
            File.WriteAllText(Path.Combine(_root, "s.txt"), "secret");
            var parameters = new ZipParameters(Path.Combine(_root, "enc"), "pw");
            new ZipAdapter().CompressFilesWithEncryption(parameters, Path.Combine(_root, "s.txt"));
            var path = ZipAdapter.ArchivePath(parameters);

            var items = ArchiveReader.List(path);

            Assert.That(items.Select(i => i.Path), Is.EqualTo(new[] { "s.txt" }));
            Assert.That(() => ArchiveReader.Extract(path, items, Path.Combine(_root, "out")), Throws.TypeOf<ArchivePasswordException>());
        }

        [Test]
        public void TruncatedSevenZip_Throws()
        {
            var path = Path.Combine(_root, "t.7z");
            File.WriteAllBytes(path, Convert.FromBase64String(SevenZip).Take(60).ToArray());
            Assert.That(() => ArchiveReader.List(path), Throws.Exception);
        }
    }
}
