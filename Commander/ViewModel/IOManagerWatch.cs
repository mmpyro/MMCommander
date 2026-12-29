using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using Commander.CommanderIO;
using Commander.Controls;
using Commander.Core;

namespace Commander.ViewModel
{
    // Follows the current folder: outside changes are merged into the shown list without the user noticing.
    public partial class IOManager
    {
        private FolderWatcher _watcher;
        private string _listedPath;
        private int _listings;
        private bool _reloading;

        // Raised before a reload edits Files; the returned action runs afterwards (the view restores focus).
        public event Func<Action> Reloading;

        private void InitWatcher()
        {
            _watcher = new FolderWatcher(() => Dispatcher.UIThread.Post(() =>
            {
                if (AppSettings.Current.AutoRefresh)
                    _ = AutoReload();
            }), message => _logger.Debug(message));
            AppSettings.Current.PropertyChanged += OnWatchSettingChanged;
        }

        private void OnWatchSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(AppSettings.AutoRefresh)) return;
            if (!AppSettings.Current.AutoRefresh)
                _watcher.Stop();
            else
            {
                Watch(_listedPath);
                _watcher.Poke();
            }
        }

        private void Watch(string path)
        {
            if (path != null && AppSettings.Current.AutoRefresh)
                _watcher.Watch(path);
        }

        public void StopWatching()
        {
            AppSettings.Current.PropertyChanged -= OnWatchSettingChanged;
            _watcher.Dispose();
        }

        // A running operation refreshes both panels itself; a drag must keep its rows.
        private bool MustWait => _proxy.IsBusy || FilePane.IsDragging || _listings > 0;

        // Lists the shown folder again and applies the difference. UI thread only.
        public async Task AutoReload()
        {
            var path = ActualPath;
            if (path != _listedPath || _files == null) return;
            if (_reloading || MustWait)
            {
                _watcher.Poke();
                return;
            }
            if (!System.IO.Directory.Exists(path))
            {
                _watcher.Stop();
                return;
            }
            _reloading = true;
            try
            {
                var listing = _listing;
                var files = await ListFiles(path, Filter, HideHidden, quiet: true);
                // A newer listing wins; it shows the current state anyway.
                if (listing != _listing || listing.IsCancellationRequested) return;
                if (MustWait)
                    _watcher.Poke();
                else
                    Merge(files);
            }
            catch (Exception ex)
            {
                _logger.Debug(string.Format("Cannot refresh {0}: {1}", path, ex.Message));
            }
            finally
            {
                _reloading = false;
            }
        }

        private static bool SameEntry(IMetadataFileStructure a, IMetadataFileStructure b) =>
            a.IsDirectory == b.IsDirectory && a.Size == b.Size && (a.Name == ".." || a.LastModifyTime == b.LastModifyTime);

        // Unchanged entries keep their objects and rows, so the grid keeps its scroll position and selection.
        private void Merge(List<IMetadataFileStructure> listed)
        {
            var old = _files.ToDictionary(f => f.FullName);
            var changedDirs = new List<IMetadataFileStructure>();
            for (int i = 0; i < listed.Count; i++)
            {
                if (!old.TryGetValue(listed[i].FullName, out var before)) continue;
                if (SameEntry(before, listed[i]))
                    listed[i] = before;
                else
                {
                    // Shared, so marks survive and a folder size still being computed lands in the new entry.
                    listed[i].MetaData = before.MetaData;
                    if (listed[i].IsDirectory)
                    {
                        listed[i].MetaData.FolderSize = null;
                        changedDirs.Add(listed[i]);
                    }
                }
            }
            // Only now: sorting by size needs the folder sizes carried over above.
            listed = Order(listed, SortColumn, SortDescending);
            if (listed.Count == _files.Count && listed.Zip(_files, ReferenceEquals).All(same => same))
                return;

            var cursor = SelectedFile;
            var index = cursor == null ? -1 : IndexOfSame(cursor, 0);
            var restore = Reloading?.Invoke();

            var keep = new HashSet<object>(listed, ReferenceEqualityComparer.Instance);
            for (int i = _files.Count - 1; i >= 0; i--)
                if (!keep.Contains(_files[i]))
                    _files.RemoveAt(i);
            for (int i = 0; i < listed.Count; i++)
            {
                if (i < _files.Count && ReferenceEquals(_files[i], listed[i])) continue;
                var at = IndexOfSame(listed[i], i);
                if (at >= 0) _files.RemoveAt(at);
                _files.Insert(i, listed[i]);
            }

            if (index >= 0)
            {
                var next = listed.FirstOrDefault(f => f.FullName == cursor.FullName)
                           ?? (listed.Count > 0 ? listed[Math.Min(index, listed.Count - 1)] : null);
                // Only when it differs: setting it again would drop a multi-row highlight.
                if (!ReferenceEquals(SelectedFile, next) || !ReferenceEquals(cursor, next))
                    SelectedFile = next;
            }
            foreach (var dir in changedDirs)
            {
                if (dir.IsSelected() && AppSettings.Current.FolderSizes)
                    ComputeFolderSize(dir);
            }
            UpdateSummary();
            restore?.Invoke();
        }

        // By reference: entry classes override Equals.
        private int IndexOfSame(IMetadataFileStructure item, int start)
        {
            for (int i = start; i < _files.Count; i++)
                if (ReferenceEquals(_files[i], item))
                    return i;
            return -1;
        }
    }
}
