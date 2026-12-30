using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Threading;

namespace IOLib
{
    // Finds plain text in one file, reading it in chunks so memory stays constant whatever the file or line size.
    public static class ContentSearch
    {
        public const int PreviewLength = 200;
        private const int ChunkSize = 64 * 1024;
        private const int SniffSize = 8 * 1024;

        /// <returns>False when there is no match, or the file is binary, unreadable or not a regular file.</returns>
        public static bool TryFind(string path, string text, bool matchCase, CancellationToken token, out int lineNumber, out string preview)
        {
            lineNumber = 0;
            preview = null;
            try
            {
                var info = new FileInfo(path);
                if (info.LinkTarget != null)
                    info = info.ResolveLinkTarget(true) as FileInfo;
                // Opening a FIFO or a device can hang the search. They report length 0, and so do files with nothing to find.
                // shortcut: a FIFO that holds unread data reports a length; a real stat() call is needed if that ever matters.
                if (info == null || !info.Exists || info.Length == 0)
                    return false;
                using var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (!stream.CanSeek || IsBinary(stream))
                    return false;
                stream.Position = 0;
                // Handles the UTF-8, UTF-16 and UTF-32 byte order marks; no mark means UTF-8.
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                return Find(reader, text, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase, token,
                    out lineNumber, out preview);
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException)
            {
                return false;
            }
        }

        private static bool IsBinary(Stream stream)
        {
            var head = new byte[SniffSize];
            var bytes = head.AsSpan(0, stream.ReadAtLeast(head, head.Length, false));
            bool wideBom = bytes.StartsWith(new byte[] { 0xFF, 0xFE }) || bytes.StartsWith(new byte[] { 0xFE, 0xFF })
                || bytes.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF });
            return !wideBom && bytes.IndexOf((byte)0) >= 0;
        }

        private static bool Find(TextReader reader, string text, StringComparison comparison, CancellationToken token,
            out int lineNumber, out string preview)
        {
            // What is kept of a very long line: enough for a match across the cut and for the preview before it.
            int keep = PreviewLength + text.Length;
            int longLine = Math.Max(ChunkSize, 4 * keep);
            var buffer = ArrayPool<char>.Shared.Rent(2 * longLine);
            try
            {
                int held = 0, line = 1;
                bool skipLineFeed = false;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    int read = reader.Read(buffer, held, buffer.Length - held);
                    int end = held + read, start = 0;
                    while (start < end)
                    {
                        if (skipLineFeed)
                        {
                            skipLineFeed = false;
                            if (buffer[start] == '\n')
                            {
                                start++;
                                continue;
                            }
                        }
                        int length = buffer.AsSpan(start, end - start).IndexOfAny('\r', '\n');
                        if (length < 0)
                            break;
                        if (Matches(buffer.AsSpan(start, length), text, comparison, out preview))
                        {
                            lineNumber = line;
                            return true;
                        }
                        skipLineFeed = buffer[start + length] == '\r';
                        start += length + 1;
                        line++;
                    }

                    // The unfinished line: searched now only if the file ended or it is too long to carry whole.
                    held = end - start;
                    if (read == 0 || held >= longLine)
                    {
                        if (Matches(buffer.AsSpan(start, held), text, comparison, out preview))
                        {
                            lineNumber = line;
                            return true;
                        }
                        if (read == 0)
                        {
                            lineNumber = 0;
                            return false;
                        }
                        start = end - keep;
                        held = keep;
                    }
                    buffer.AsSpan(start, held).CopyTo(buffer);
                }
            }
            finally
            {
                ArrayPool<char>.Shared.Return(buffer);
            }
        }

        private static bool Matches(ReadOnlySpan<char> line, string text, StringComparison comparison, out string preview)
        {
            preview = null;
            int at = line.IndexOf(text, comparison);
            if (at < 0)
                return false;
            // A long line is shown from a little before the match.
            int from = Math.Max(0, Math.Min(at - 40, line.Length - PreviewLength));
            preview = line.Slice(from, Math.Min(PreviewLength, line.Length - from)).Trim().ToString();
            return true;
        }
    }
}
