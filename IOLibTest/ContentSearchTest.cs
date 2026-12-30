using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using IOLib;
using NUnit.Framework;

namespace IOLibTest
{
    [TestFixture]
    public class ContentSearchTest
    {
        private string _root;

        [SetUp]
        public void Before() =>
            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mmc-content-" + Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void After() => Directory.Delete(_root, true);

        private string Write(string name, string content, Encoding encoding = null)
        {
            var path = Path.Combine(_root, name);
            File.WriteAllText(path, content, encoding ?? new UTF8Encoding(false));
            return path;
        }

        private List<FileStructure> Search(string text, string phrase = "", bool matchCase = false, MatchOptions match = MatchOptions.Contains)
        {
            var found = new List<FileStructure>();
            var manager = new DirectoryManager(new FileFactory());
            manager.OnFindFile += file => found.Add((FileStructure)file);
            manager.SearchFiles(new SearchParameters(_root, phrase, true) { Text = text, TextMatchCase = matchCase, MatchOptions = match });
            return found.OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        }

        [TestCase("\n")]
        [TestCase("\r\n")]
        [TestCase("\r")]
        public void ReportsFirstMatchingLineAndTrimmedPreview(string newLine)
        {
            Write("a.txt", string.Join(newLine, "one", "", "   the Needle here  ", "needle again"));

            var file = Search("needle").Single();

            Assert.That((file.LineNumber, file.Preview), Is.EqualTo((3, "the Needle here")));
        }

        [Test]
        public void MatchCase_AndNamePhrase_AreBothApplied()
        {
            Write("a.txt", "Needle");
            Write("b.txt", "needle");
            Write("b.md", "needle");

            Assert.That(Search("needle", "txt", true).Select(f => f.Name), Is.EqualTo(new[] { "b.txt" }));
            Assert.That(Search("needle", match: MatchOptions.WholeWord), Has.Count.EqualTo(3), "an empty name means every file");
        }

        [Test]
        public void ReadsByteOrderMarks_SkipsBinaryAndEmptyFiles()
        {
            Write("utf8bom.txt", "żółw needle", new UTF8Encoding(true));
            Write("utf16le.txt", "żółw needle", Encoding.Unicode);
            Write("utf16be.txt", "żółw needle", Encoding.BigEndianUnicode);
            Write("utf32.txt", "żółw needle", Encoding.UTF32);
            Write("binary.bin", "needle\0");
            Write("empty.txt", "");

            Assert.That(Search("ŻÓŁW needle").Select(f => f.Name),
                Is.EqualTo(new[] { "utf16be.txt", "utf16le.txt", "utf32.txt", "utf8bom.txt" }));
        }

        // Every position around the read chunks, on a short line and inside a very long one.
        [Test]
        public void FindsMatchAcrossChunkBoundaries()
        {
            foreach (var at in new[] { 64 * 1024, 128 * 1024, 192 * 1024 })
                for (int shift = -7; shift <= 1; shift += 2)
                    Write($"long{at + shift}.txt", new string('x', at + shift) + "needle" + new string('y', 70000));
            Write("lines.txt", string.Concat(Enumerable.Repeat("0123456789\r\n", 20000)) + "needle");

            var found = Search("needle");

            Assert.That(found, Has.Count.EqualTo(16));
            Assert.That(found.Single(f => f.Name == "lines.txt").LineNumber, Is.EqualTo(20001));
            Assert.That(found.Where(f => f.Name != "lines.txt").Select(f => f.LineNumber), Is.All.EqualTo(1));
            Assert.That(found.Select(f => f.Preview.Length), Is.All.LessThanOrEqualTo(ContentSearch.PreviewLength));
            Assert.That(found.Select(f => f.Preview), Is.All.Contains("needle"));
        }

        [Test]
        public void LockedOrUnreadableFile_IsSkipped()
        {
            Write("ok.txt", "needle");
            var locked = Write("locked.txt", "needle");
            using var hold = OperatingSystem.IsWindows() ? new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(locked, UnixFileMode.None);
            if (!OperatingSystem.IsWindows() && Environment.UserName == "root")
                Assert.Ignore("root reads everything");

            Assert.That(Search("needle").Select(f => f.Name), Is.EqualTo(new[] { "ok.txt" }));
        }

        [Test, CancelAfter(20000)]
        public void Fifo_AndLinkToIt_AreNotOpened()
        {
            if (OperatingSystem.IsWindows())
                Assert.Ignore("no FIFOs");
            using (var mkfifo = Process.Start("mkfifo", new[] { Path.Combine(_root, "pipe") }))
                mkfifo.WaitForExit();
            File.CreateSymbolicLink(Path.Combine(_root, "pipelink"), Path.Combine(_root, "pipe"));
            File.CreateSymbolicLink(Path.Combine(_root, "broken"), Path.Combine(_root, "missing"));
            File.CreateSymbolicLink(Path.Combine(_root, "good"), Write("a.txt", "needle"));

            Assert.That(Search("needle").Select(f => f.Name), Is.EqualTo(new[] { "a.txt", "good" }));
        }

        [Test]
        public void Cancel_StopsBetweenFilesThatDoNotMatch_AndInsideAFile()
        {
            for (int i = 0; i < 5; i++)
                Write(i + ".txt", "nothing");
            using var cancel = new CancellationTokenSource();
            var checkedFiles = new List<int>();
            var manager = new DirectoryManager(new FileFactory());
            manager.OnFileChecked += count => { checkedFiles.Add(count); cancel.Cancel(); };

            Assert.Throws<OperationCanceledException>(() =>
                manager.SearchFiles(new SearchParameters(_root, "nomatch"), cancel.Token));
            Assert.That(checkedFiles, Is.EqualTo(new[] { 1 }));
            Assert.Throws<OperationCanceledException>(() =>
                ContentSearch.TryFind(Path.Combine(_root, "0.txt"), "needle", false, cancel.Token, out _, out _));
        }
    }
}
