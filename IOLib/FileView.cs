using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IOLib
{
    // What the F3 viewer reads: at most one page of a file, as text lines or hex rows.
    public static class FileView
    {
        // shortcut: text shows the first or the last 20 MB, hex the first 4 MB. Upgrade to paging if needed.
        public const int TextLimit = 20 * 1024 * 1024;
        public const int HexLimit = 4 * 1024 * 1024;
        public const int HexWidth = 16;
        public const int MaxLine = 10_000;

        // Null when there is nothing to read. FIFOs and devices report length 0, so they are never opened
        // (opening a FIFO blocks until somebody writes to it).
        public static FileStream Open(string path)
        {
            var target = File.ResolveLinkTarget(path, true)?.FullName ?? path;
            if (new FileInfo(target).Length == 0) return null;
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.CanSeek) return stream;
            stream.Dispose();
            throw new IOException("Not a regular file");
        }

        public static bool LooksBinary(Stream stream)
        {
            var head = Read(stream, 0, 8192);
            return BomEncoding(head) == null && Array.IndexOf(head, (byte)0) >= 0;
        }

        public static byte[] ReadHex(Stream stream, int limit = HexLimit) => Read(stream, 0, limit);

        public static string HexRow(byte[] data, int off)
        {
            var text = new StringBuilder(HexWidth * 4 + 1);
            for (int i = off; i < off + HexWidth; i++)
                text.Append(i < data.Length ? data[i].ToString("x2") + " " : "   ");
            text.Append(' ');
            for (int i = off; i < Math.Min(off + HexWidth, data.Length); i++)
                text.Append(data[i] >= 0x20 && data[i] < 0x7F ? (char)data[i] : '.');
            return text.ToString();
        }

        // Encoding: BOM, else UTF-8, else Latin-1.
        public static TextPage ReadText(Stream stream, bool fromEnd, int limit = TextLimit)
        {
            var bom = BomEncoding(Read(stream, 0, 4));
            int skip = bom?.GetPreamble().Length ?? 0;
            long length = stream.Length;
            bool truncated = length - skip > limit;
            long start = skip;
            if (truncated && fromEnd)
            {
                // Keep UTF-16/32 aligned to whole code units.
                int unit = bom is UTF32Encoding ? 4 : bom is UnicodeEncoding ? 2 : 1;
                start = length - limit;
                start += (unit - (start - skip) % unit) % unit;
            }
            var bytes = Read(stream, start, limit);

            var encoding = bom ?? new UTF8Encoding(false, true);
            int first = 0;
            // A tail can start in the middle of a UTF-8 character.
            if (start > skip && encoding is UTF8Encoding)
                while (first < Math.Min(3, bytes.Length) && (bytes[first] & 0xC0) == 0x80) first++;
            string text;
            try
            {
                text = Decode(encoding, bytes, first, !truncated || fromEnd);
            }
            catch (DecoderFallbackException)
            {
                encoding = Encoding.Latin1;
                text = encoding.GetString(bytes);
            }
            var name = encoding == Encoding.Latin1 ? "Latin-1" : encoding.WebName.ToUpperInvariant();
            return new TextPage(text, name, truncated, dropFirstLine: truncated && fromEnd);
        }

        // Without flush, a character cut off at the end of the chunk is left out instead of failing.
        private static string Decode(Encoding encoding, byte[] bytes, int first, bool flush)
        {
            var decoder = encoding.GetDecoder();
            var chars = new char[encoding.GetMaxCharCount(bytes.Length - first)];
            return new string(chars, 0, decoder.GetChars(bytes, first, bytes.Length - first, chars, 0, flush));
        }

        // UTF-8 with a BOM does not throw on bad bytes: the BOM settles the encoding.
        private static Encoding BomEncoding(byte[] b)
        {
            if (b.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return new UTF8Encoding(true);
            // UTF-32 LE starts like the UTF-16 LE BOM, so it is checked first.
            if (b.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) return new UTF32Encoding(false, true);
            if (b.AsSpan().StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) return new UTF32Encoding(true, true);
            if (b.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) return Encoding.Unicode;
            if (b.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) return Encoding.BigEndianUnicode;
            return null;
        }

        private static byte[] Read(Stream stream, long start, int count)
        {
            stream.Position = start;
            var bytes = new byte[Math.Max(0, Math.Min(count, stream.Length - start))];
            // The file can shrink while it is read.
            int read = stream.ReadAtLeast(bytes, bytes.Length, false);
            if (read < bytes.Length) Array.Resize(ref bytes, read);
            return bytes;
        }
    }

    // Decoded text with line offsets; lines become strings only when shown.
    public class TextPage
    {
        private readonly string _text;
        private readonly List<(int Start, int Length)> _lines = new List<(int, int)>();

        public TextPage(string text, string encoding, bool truncated, bool dropFirstLine)
        {
            _text = text;
            Encoding = encoding;
            Truncated = truncated;
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\r' && text[i] != '\n') continue;
                Add(start, i - start);
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                start = i + 1;
            }
            if (start < text.Length) Add(start, text.Length - start);
            if (dropFirstLine && _lines.Count > 1) _lines.RemoveAt(0);
        }

        public string Encoding { get; }
        public bool Truncated { get; }
        public bool HasCutLines { get; private set; }
        public int Count => _lines.Count;

        private void Add(int start, int length)
        {
            _lines.Add((start, length));
            HasCutLines |= length > FileView.MaxLine;
        }

        public string Line(int i)
        {
            var (start, length) = _lines[i];
            return length > FileView.MaxLine ? _text.Substring(start, FileView.MaxLine) + " … [cut]" : _text.Substring(start, length);
        }

        // Searches the whole line, also the part that is not shown.
        public bool Contains(int i, string query) =>
            _text.AsSpan(_lines[i].Start, _lines[i].Length).Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}
