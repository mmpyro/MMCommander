using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Commander.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using IOLib;
using LogLib;
using SkiaSharp;

namespace Commander.ViewModel
{
    public record ViewerLine(int Index, string Text);

    // Rows created on demand, so the virtualized list only builds the lines on screen.
    public class ViewerLines : IList
    {
        private readonly Func<int, string> _line;

        public ViewerLines(int count, Func<int, string> line)
        {
            Count = count;
            _line = line;
        }

        public int Count { get; }
        public object this[int index] { get => new ViewerLine(index, _line(index)); set => throw new NotSupportedException(); }
        public int IndexOf(object value) => value is ViewerLine line && line.Index < Count && line.Equals(this[line.Index]) ? line.Index : -1;
        public bool Contains(object value) => IndexOf(value) >= 0;
        public IEnumerator GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public int Add(object value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public void Insert(int index, object value) => throw new NotSupportedException();
        public void Remove(object value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
        public void CopyTo(Array array, int index) { for (int i = 0; i < Count; i++) array.SetValue(this[i], index + i); }
    }

    // The F3 viewer: one file of the panel listing as an image, text lines or hex rows. Read-only.
    public class ViewerVM : ObservableObject, IDisposable
    {
        public const int MaxImageSide = 4096;

        private enum Mode { Auto, Text, Hex }

        private sealed class Content
        {
            public Bitmap Image;
            public IList Rows;
            public Func<int, string, bool> Contains;
            public string Message, Status;
            public bool Hex, Truncated;
        }

        private readonly IReadOnlyList<string> _files;
        private readonly ILogger _logger;
        private readonly Action<string> _edit;
        private int _index;
        private Mode _mode;
        private bool _fromEnd;
        // A load that finishes after a newer one started is thrown away.
        private int _version;
        private Content _content = new Content { Rows = Array.Empty<ViewerLine>() };
        private bool _isLoading;
        private int _cursor = -1;
        private string _lastQuery;

        public ViewerVM(IReadOnlyList<string> files, int index, ILogger logger, Action<string> edit)
        {
            _files = files;
            _index = index;
            _logger = logger;
            _edit = edit;
        }

        public string FilePath => _files[_index];
        public string Name => Path.GetFileName(FilePath);
        public Bitmap Image => _content.Image;
        public IList Rows => _content.Rows;
        public string Message => _content.Message;
        public string Status => _isLoading ? "Loading…" : _content.Status;
        public bool ShowList => Image == null && Message == null;
        public bool CanToggleEnd => _content.Truncated && !_content.Hex;
        public string EndText => _fromEnd ? "Start of file" : "End of file";

        public bool IsLoading
        {
            get => _isLoading;
            private set { _isLoading = value; OnPropertyChanged(string.Empty); }
        }

        public int CursorIndex
        {
            get => _cursor;
            set => SetProperty(ref _cursor, value);
        }

        // Previous (-1) or next (+1) file of the listing; stops at both ends.
        public Task Step(int delta)
        {
            int index = Math.Clamp(_index + delta, 0, _files.Count - 1);
            if (index == _index) return Task.CompletedTask;
            _index = index;
            _mode = Mode.Auto;
            _fromEnd = false;
            return Load();
        }

        public Task ToggleHex()
        {
            _mode = !_content.Hex ? Mode.Hex : Thumbnail.IsImage(FilePath) ? Mode.Auto : Mode.Text;
            return Load();
        }

        public Task ToggleEnd()
        {
            if (!CanToggleEnd) return Task.CompletedTask;
            _fromEnd = !_fromEnd;
            return Load();
        }

        public void Edit() => _edit(FilePath);

        public async Task Load()
        {
            int version = ++_version;
            var path = FilePath;
            var mode = _mode;
            bool fromEnd = _fromEnd;
            Show(new Content { Rows = Array.Empty<ViewerLine>() });
            IsLoading = true;
            var content = await Task.Run(() => Read(path, mode, fromEnd));
            if (version != _version)
            {
                content.Image?.Dispose();
                return;
            }
            Show(content);
            // A tail opens at its last line.
            CursorIndex = fromEnd && content.Truncated && !content.Hex ? content.Rows.Count - 1 : content.Rows.Count > 0 ? 0 : -1;
            IsLoading = false;
        }

        private void Show(Content content)
        {
            var old = _content.Image;
            CursorIndex = -1;
            _lastQuery = null;
            _content = content;
            OnPropertyChanged(string.Empty);
            old?.Dispose();
        }

        // Moves the cursor to the next or previous row with the text, wrapping around.
        public bool Find(string query, bool forward)
        {
            int count = Rows.Count;
            if (string.IsNullOrEmpty(query) || count == 0) return false;
            int step = forward ? 1 : count - 1;
            int i = CursorIndex < 0 ? (forward ? count - 1 : 0) : CursorIndex;
            // The first search also looks at the row under the cursor.
            if (CursorIndex == 0 && forward && query != _lastQuery) i = count - 1;
            _lastQuery = query;
            for (int n = 0; n < count; n++)
            {
                i = (i + step) % count;
                if (!_content.Contains(i, query)) continue;
                CursorIndex = i;
                return true;
            }
            return false;
        }

        private Content Read(string path, Mode mode, bool fromEnd)
        {
            var content = new Content { Rows = Array.Empty<ViewerLine>() };
            try
            {
                using var stream = FileView.Open(path);
                if (stream == null)
                {
                    content.Message = content.Status = "Empty file";
                    return content;
                }
                var size = string.Format("{0:N0} bytes", stream.Length);
                string warning = null;
                if (mode == Mode.Auto && Thumbnail.IsImage(path))
                {
                    content.Image = Decode(stream);
                    if (content.Image != null)
                    {
                        content.Status = string.Format("Image · {0} × {1} px shown · {2}", content.Image.PixelSize.Width, content.Image.PixelSize.Height, size);
                        return content;
                    }
                    warning = " · Cannot decode image";
                }
                if (mode == Mode.Hex || (mode == Mode.Auto && FileView.LooksBinary(stream)))
                {
                    var data = FileView.ReadHex(stream);
                    content.Hex = true;
                    content.Truncated = stream.Length > data.Length;
                    var rows = new ViewerLines((data.Length + FileView.HexWidth - 1) / FileView.HexWidth,
                        i => (i * FileView.HexWidth).ToString("X8") + "  " + FileView.HexRow(data, i * FileView.HexWidth));
                    content.Rows = rows;
                    content.Contains = (i, q) => ((ViewerLine)rows[i]).Text.Contains(q, StringComparison.OrdinalIgnoreCase);
                    content.Status = "Hex · " + size + (content.Truncated ? " · Truncated: first 4 MB shown" : "") + warning;
                    return content;
                }
                var page = FileView.ReadText(stream, fromEnd);
                content.Truncated = page.Truncated;
                content.Rows = new ViewerLines(page.Count, page.Line);
                content.Contains = page.Contains;
                content.Status = "Text · " + page.Encoding + " · " + size
                    + (page.Truncated ? " · Truncated: " + (fromEnd ? "last" : "first") + " 20 MB shown" : "")
                    + (page.HasCutLines ? string.Format(" · long lines cut at {0:N0} characters", FileView.MaxLine) : "")
                    + warning;
            }
            catch (Exception ex)
            {
                _logger.Error(string.Format("Cannot view {0}: {1}", path, ex.Message));
                content.Message = content.Status = "Cannot open: " + ex.Message;
            }
            return content;
        }

        // Null when it is not a picture. Big pictures are decoded smaller, longest side first.
        private static Bitmap Decode(Stream stream)
        {
            try
            {
                SKImageInfo info;
                using (var data = new SKManagedStream(stream, false))
                using (var codec = SKCodec.Create(data))
                {
                    if (codec == null) return null;
                    info = codec.Info;
                }
                stream.Position = 0;
                if (Math.Max(info.Width, info.Height) <= MaxImageSide) return new Bitmap(stream);
                return info.Width >= info.Height ? Bitmap.DecodeToWidth(stream, MaxImageSide) : Bitmap.DecodeToHeight(stream, MaxImageSide);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                stream.Position = 0;
            }
        }

        public void Dispose()
        {
            _version++;
            Show(new Content { Rows = Array.Empty<ViewerLine>() });
        }
    }
}
