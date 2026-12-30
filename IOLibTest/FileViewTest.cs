using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using IOLib;
using NUnit.Framework;

namespace IOLibTest
{
    public class FileViewTest
    {
        private string _dir;

        [SetUp]
        public void Before() => _dir = Directory.CreateDirectory(Path.Combine(TestPaths.Root, Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void After() => Directory.Delete(_dir, true);

        private string Make(byte[] bytes)
        {
            var path = Path.Combine(_dir, Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private TextPage Text(byte[] bytes, bool fromEnd = false, int limit = FileView.TextLimit)
        {
            using var stream = FileView.Open(Make(bytes));
            return FileView.ReadText(stream, fromEnd, limit);
        }

        private static string[] Lines(TextPage page) => Enumerable.Range(0, page.Count).Select(page.Line).ToArray();

        [Test]
        public void Utf8_SplitsAllLineEndings()
        {
            var page = Text(Encoding.UTF8.GetBytes("zażółć\r\nb\rc\n\nlast"));
            Assert.That(Lines(page), Is.EqualTo(new[] { "zażółć", "b", "c", "", "last" }));
            Assert.That(page.Encoding, Is.EqualTo("UTF-8"));
            Assert.That(page.Truncated, Is.False);
        }

        [Test]
        public void TrailingNewline_AddsNoEmptyLine() => Assert.That(Lines(Text(Encoding.UTF8.GetBytes("a\n"))), Is.EqualTo(new[] { "a" }));

        [Test]
        public void InvalidUtf8_FallsBackToLatin1()
        {
            var page = Text(new byte[] { (byte)'a', 0xE9 });
            Assert.That(page.Line(0), Is.EqualTo("aé"));
            Assert.That(page.Encoding, Is.EqualTo("Latin-1"));
        }

        [Test]
        public void Bom_PicksTheEncoding_InHeadAndTail()
        {
            var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("first\nsecond\nthird")).ToArray();
            Assert.That(Lines(Text(bytes)), Is.EqualTo(new[] { "first", "second", "third" }));
            Assert.That(Text(bytes, fromEnd: true, limit: 15).Line(0), Is.EqualTo("third"));
        }

        [Test]
        public void Truncated_HeadAndTail_DoNotBreakUtf8Characters()
        {
            var bytes = Encoding.UTF8.GetBytes("ąąą\nbbb\nęęę");
            var head = Text(bytes, limit: 5);
            Assert.That(Lines(head), Is.EqualTo(new[] { "ąą" }));
            Assert.That((head.Truncated, head.Encoding), Is.EqualTo((true, "UTF-8")));
            // The cut first line of the tail is dropped.
            var tail = Text(bytes, fromEnd: true, limit: 9);
            Assert.That(Lines(tail), Is.EqualTo(new[] { "ęęę" }));
            Assert.That((tail.Truncated, tail.Encoding), Is.EqualTo((true, "UTF-8")));
        }

        [Test]
        public void LongLine_IsCutForDisplay_ButSearchedWhole()
        {
            var page = Text(Encoding.UTF8.GetBytes(new string('x', FileView.MaxLine + 5) + "needle\nshort"));
            Assert.That(page.Line(0).Length, Is.LessThan(FileView.MaxLine + 20));
            Assert.That(page.HasCutLines, Is.True);
            Assert.That(page.Contains(0, "NEEDLE"), Is.True);
            Assert.That(page.Contains(1, "needle"), Is.False);
        }

        [Test]
        public void NulByte_LooksBinary_UnlessThereIsABom()
        {
            using var binary = FileView.Open(Make(new byte[] { 1, 0, 2 }));
            using var utf16 = FileView.Open(Make(new byte[] { 0xFF, 0xFE, (byte)'a', 0 }));
            Assert.That(FileView.LooksBinary(binary), Is.True);
            Assert.That(FileView.LooksBinary(utf16), Is.False);
        }

        [Test]
        public void HexRow_MatchesTheCompareWindowFormat()
        {
            var data = Encoding.ASCII.GetBytes("AB\n");
            Assert.That(FileView.HexRow(data, 0), Is.EqualTo("41 42 0a " + new string(' ', 13 * 3) + " AB."));
        }

        [Test]
        public void ReadHex_StopsAtTheLimit()
        {
            using var stream = FileView.Open(Make(new byte[100]));
            Assert.That(FileView.ReadHex(stream, 40), Has.Length.EqualTo(40));
        }

        [Test]
        public void EmptyFile_IsNotOpened() => Assert.That(FileView.Open(Make(Array.Empty<byte>())), Is.Null);

        [Test]
        public void MissingFileAndFolder_Throw()
        {
            Assert.That(() => FileView.Open(Path.Combine(_dir, "no")), Throws.InstanceOf<IOException>());
            Assert.That(() => FileView.Open(_dir), Throws.Exception);
        }

        [Test, CancelAfter(10000)]
        [Platform(Exclude = "Win")]
        public void Fifo_AndALinkToIt_AreNeverOpened()
        {
            var fifo = Path.Combine(_dir, "pipe");
            using (var p = Process.Start("mkfifo", new[] { fifo })) p.WaitForExit();
            var link = Path.Combine(_dir, "a-long-link-name-to-the-pipe");
            File.CreateSymbolicLink(link, fifo);
            Assert.That(FileView.Open(fifo), Is.Null);
            Assert.That(FileView.Open(link), Is.Null);
        }
    }
}
