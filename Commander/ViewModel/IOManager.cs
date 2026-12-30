using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Commander.CommanderIO;
using Commander.View;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using IOLib;
using Commander.Core;
using Commander.Messages;
using Search;

namespace Commander.ViewModel
{
    public partial class IOManager : ObservableObject, IFileNotifier, IIOManager
    {
        #region Methods
        // Marked files, or the file under the cursor when nothing is marked (like Total Commander).
        public List<IMetadataFileStructure> SelectedFiles()
        {
            var marked = _files.Where(t => t.IsSelected()).ToList();
            if (marked.Count == 0 && SelectedFile != null && SelectedFile.Name != "..")
                marked.Add(SelectedFile);
            return marked;
        }

        // Dragging a marked file takes every marked file; dragging an unmarked one takes only that file.
        public List<IMetadataFileStructure> DraggedFiles(IMetadataFileStructure grabbed)
        {
            if (grabbed.IsSelected())
                return SelectedFiles();
            return grabbed.Name == ".." ? new List<IMetadataFileStructure>() : new List<IMetadataFileStructure> { grabbed };
        }

        // Files dropped on this panel go into its current folder.
        public Task DropFiles(IEnumerable<string> paths, bool move) => LocalAsync(() => _proxy.DropFiles(paths, CurrentDir, move))();

        public Func<string, bool> FilterPredicate()
        {
            var filter = Filter;
            if (string.IsNullOrEmpty(filter)) return null;
            return path => _syntaxParser.Perform(filter, new IAbstractFileStructure[] { new FileStructure(path) }).Count > 0;
        }

        public void LoadDrivers()
        {
            Drives = new ObservableCollection<DriveStruct>(_fileManager.GetDrives());
        }

        private void EnterIntoDir()
        {
            if (SelectedFile == null)
                return;
            if (SelectedFile.IsDirectory || (SelectedFile is not ArchiveEntryStructure && ArchivePath.Is(SelectedFile.FullName)))
                ActualPath = SelectedFile.FullName;
            else if (InArchive)
                Refuse();
        }

        // True while the panel shows, or is about to show, the inside of an archive.
        public bool InArchive => _files?.Any(f => f is ArchiveEntryStructure) == true || ArchivePath.Is(ActualPath);

        private void Refuse() => _logger.Error(ArchivePath.NotAvailable);

        // Wraps a command that works on real files only.
        private Action Local(Action action) => () => { if (InArchive) Refuse(); else action(); };

        private Func<Task> LocalAsync(Func<Task> action) => () =>
        {
            if (!InArchive) return action();
            Refuse();
            return Task.CompletedTask;
        };

        private async Task ChooseDirectory()
        {
            var path = await WindowHost.PickFolder(ActualPath);
            if (path != null)
                ActualPath = path;
        }

        private void SelectAllFiles()
        {
            Files.ToList().ForEach(t => t.PermanentSelect());
            CountSelectedFiles();
        }

        private void SelectByType()
        {
            if (SelectedFile != null && !string.IsNullOrEmpty(SelectedFile.Ext))
            {
                Files.Where(t => t.Ext == SelectedFile.Ext).ToList().ForEach(t => t.PermanentSelect());
                CountSelectedFiles();
            }
        }

        private void CountSelectedFiles()
        {
            CurrentOperation = "Selected elements: " + Files.Count(t => t.IsSelected());
            UpdateSummary();
        }

        private void ReversFileSelection()
        {
            Files.ToList().ForEach(t => t.SelectFile());
            CountSelectedFiles();
        }

        private void Refresh()
        {
            FilterFiles();
        }

        private void SetFocus()
        {
            if (_focus)
            {
                _messanger.Send(new SetFocusMessage
                {
                    GridName = _type.ToString(),
                    SelectedFile = GetFile()
                });
            }
        }

        private void SwitchFocus()
        {
            IsActive = false;
            SecondManager.IsActive = true;
            SecondManager.SetFocus();
        }

        private IMetadataFileStructure GetFile()
        {
            if (SelectedFile != null)
                return SelectedFile;
            else if(Files.Any())
                return Files.First();
            return null;
        }

        public void FilterFiles()
        {
            Dispatcher.UIThread.Post(() => _ = LoadFiles(TimeSpan.Zero));
        }

        // Lists ActualPath, applies Filter, and drops the result if a newer call started meanwhile (BUG-11).
        private async Task LoadFiles(TimeSpan delay)
        {
            _listing.Cancel();
            var listing = _listing = new CancellationTokenSource();
            var path = ActualPath;
            var filter = Filter;
            var hideHidden = HideHidden;
            _listings++;
            try
            {
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, listing.Token);
                // The path box updates ActualPath on every keystroke; ignore paths that don't exist (yet).
                string archive = null;
                if (!System.IO.Directory.Exists(path) && !ArchivePath.TryParse(path, out archive, out _))
                    return;
                var space = Task.Run(() => _fileManager.GetSpace(archive ?? path));
                // Watch from before the read, so nothing changed meanwhile is missed.
                Watch(path);
                var files = await ListFiles(path, filter, hideHidden, quiet: false, archive != null);
                if (files == null)
                {
                    // No such folder in the archive: the old listing stays, so keep following it.
                    if (!listing.IsCancellationRequested)
                        Watch(_listedPath);
                    return;
                }
                if (!listing.IsCancellationRequested)
                {
                    Files = new ObservableCollection<IMetadataFileStructure>(Order(files, SortColumn, SortDescending));
                    _listedPath = path;
                    OnListed(path);
                    Space = await space;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                // The old folder is still shown, so keep following it (unless a newer listing already moved on).
                if (!listing.IsCancellationRequested)
                    Watch(_listedPath);
                // e.g. access denied: say so instead of showing an empty folder (BUG-13).
                _logger.Error(string.Format("Cannot open {0}: {1}", path, ex.Message));
                if (!listing.IsCancellationRequested)
                    LeaveBrokenArchive(path);
            }
            finally
            {
                _listings--;
            }
        }

        // A damaged archive: stay where the panel was, or go to its folder when there is nowhere to stay.
        private void LeaveBrokenArchive(string path)
        {
            if (!ArchivePath.TryParse(path, out var archive, out _))
                return;
            var last = ActiveTab.Path;
            if (ArchivePath.TryParse(last, out var same, out _) && same == archive)
                ActualPath = System.IO.Path.GetDirectoryName(archive);
            else
            {
                _actualPath = last;
                OnPropertyChanged(nameof(ActualPath));
            }
        }

        private async Task<List<IMetadataFileStructure>> ListFiles(string path, string filter, bool hideHidden, bool quiet, bool archive = false)
        {
            var files = archive
                ? (await Task.Run(() => ArchivePath.List(path)))?.Cast<IAbstractFileStructure>().ToList()
                : await _fileManager.GetAllStructuresAsync(path);
            if (files == null)
                return null;
            if (hideHidden)
                files = files.Where(f => f.Name == ".." || !f.Name.StartsWith('.')).ToList();
            if (!string.IsNullOrEmpty(filter))
            {
                try
                {
                    files = await _syntaxParser.PerformAsync(filter, files.ToArray());
                }
                catch (Exception ex)
                {
                    if (!quiet)
                        _logger.Error("Invalid filter: " + ex.Message);
                }
            }
            return files.Cast<IMetadataFileStructure>().ToList();
        }

        public void SetBusyApp()
        {
            _messanger.Send(new PulseMessage());
        }

        public void Notify(string msg)
        {
            Dispatcher.UIThread.Post(() => CurrentOperation = msg);
        }

        public void UnsetBusyApp()
        {
            _messanger.Send(new WaitMessage());
            Dispatcher.UIThread.Post(() =>
            {
                CurrentOperation = string.Empty;
                FilterFiles();
                _secondManager.FilterFiles();
                SetFocus();
            });
        }

        private async Task ShowShortcutsWindow()
        {
            var selected = await WindowHost.ShowDialog<string>(() => new ShortcutsWindow(_shortcutManager));
            if (selected != null)
                ActualPath = selected;
        }

        private async Task ShowHistory()
        {
            var selected = await WindowHost.ShowDialog<string>(() => new HistoryWindow(_historyManager.GetHistory()));
            if (selected != null)
                ActualPath = selected;
        }

        private void EvaluatePath(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                _actualPath = _driveLetter;
            }
            else if (_pathResolver.ContainsPath(value))
            {
                string path = _pathResolver.GetPath(value);
                _actualPath = path;
                _historyManager.Add(path);
            }
            else
            {
                _actualPath = value;
                _historyManager.Add(value);
            }
        }

        // The logger raises GUI events; MainVM marshals them to the UI thread, so these are safe from any thread.
        public void LogDebug(string message)
        {
            _logger.Debug(message);
        }

        public void LogError(Exception ex, string message = null)
        {
            if(ex is NullReferenceException)
                _logger.Error("Any file was selected");
            else if (string.IsNullOrEmpty(message))
                _logger.Error(ex);
            else
                _logger.Error(message, ex);
        }

        public void LogInfo(string message)
        {
            _logger.Info(message);
        }

        public void LogError(string message)
        {
            _logger.Error(message);
        }

        public void ShowTreeWindow()
        {
            string path = SelectedFile != null && SelectedFile.IsDirectory ? SelectedFile.FullName : ActualPath;
            WindowHost.Show(() => new TreeWindow(path, this));
        }

        private void ShowPluginWindow()
        {
            var files = SelectedFiles().Select(t => t.FullName).ToList();
            WindowHost.Show(() => new PluginWindow(_pluginManager, ActualPath, files, _logger));
        }
        #endregion

        #region Property
        public IMetadataFileStructure CurrentDir
        {
            get
            {
                return (IMetadataFileStructure)_fileManager.GetDirFromPath(ActualPath);
            }
        }

        public IMetadataFileStructure SeccondManagerCurrentDir
        {
            get
            {
                return (IMetadataFileStructure)_fileManager.GetDirFromPath(_secondManager.ActualPath);
            }
        }

        // Typing in the filter box waits 1 s for more input before listing (was Rx Throttle).
        public string Filter
        {
            get { return _filter; }
            set
            {
                if (SetProperty(ref _filter, value))
                    _ = LoadFiles(string.IsNullOrEmpty(value) ? TimeSpan.Zero : TimeSpan.FromSeconds(1));
            }
        }

        // Hides entries whose name starts with '.' (Ctrl+H); ".." always stays.
        public bool HideHidden
        {
            get { return _hideHidden; }
            set
            {
                if (SetProperty(ref _hideHidden, value))
                {
                    OnPropertyChanged(nameof(ShowHidden));
                    FilterFiles();
                }
            }
        }

        // Column the panel is sorted by: "Name", "Ext", "Size" or "Modified" (the grid's SortMemberPath).
        public string SortColumn
        {
            get => _sortColumn;
            private set => SetProperty(ref _sortColumn, value);
        }

        public bool SortDescending
        {
            get => _sortDescending;
            private set => SetProperty(ref _sortDescending, value);
        }

        // Same column flips the direction; a new column starts ascending. Re-orders in place so marks stay.
        public void SortBy(string column)
        {
            if (column == SortColumn)
                SortDescending = !SortDescending;
            else
            {
                SortColumn = column;
                SortDescending = false;
            }
            if (_files == null)
                return;
            var current = SelectedFile;
            Files = new ObservableCollection<IMetadataFileStructure>(Order(_files, SortColumn, SortDescending));
            SelectedFile = current;
            SetFocus();
        }

        private static readonly StringComparer Names = StringComparer.Create(new System.Globalization.CultureInfo("en"), true);

        // ".." first, then folders, then files; each group by the column, ties by name.
        public static List<IMetadataFileStructure> Order(IEnumerable<IMetadataFileStructure> files, string column, bool desc)
        {
            // Same number the Size column shows: a folder's computed size once it is known.
            static long SizeOf(IMetadataFileStructure f) => f.IsDirectory ? f.MetaData.FolderSize ?? 0 : f.Size;
            Comparison<IMetadataFileStructure> by = column switch
            {
                "Ext" => (a, b) => Names.Compare(a.Ext, b.Ext),
                "Size" => (a, b) => SizeOf(a).CompareTo(SizeOf(b)),
                "Modified" => (a, b) => a.LastModifyTime.CompareTo(b.LastModifyTime),
                _ => (a, b) => 0,
            };
            Comparison<IMetadataFileStructure> full = (a, b) =>
            {
                int c = by(a, b);
                if (c == 0)
                    c = Names.Compare(a.Name, b.Name);
                return desc ? -c : c;
            };
            return files.OrderBy(f => f.Name != "..").ThenBy(f => !f.IsDirectory)
                .ThenBy(f => f, Comparer<IMetadataFileStructure>.Create(full)).ToList();
        }

        // The toolbar eye is "show hidden", the inverse of HideHidden.
        public bool ShowHidden
        {
            get => !HideHidden;
            set => HideHidden = !value;
        }

        // "Io1" / "Io2": matches the FilePane GridName.
        public string Name => _type.ToString();

        // The panel that last had keyboard focus; the toolbar, menus and F-keys act on it.
        public bool IsActive
        {
            get => _focus;
            set => SetProperty(ref _focus, value);
        }

        public string CurrentOperation
        {
            get { return _currentOperation; }
            set
            {
                _currentOperation = value;
                OnPropertyChanged();
            }
        }

        public IOManager SecondManager
        {
            get { return _secondManager; }
            set
            {
                _secondManager = value;
                OnPropertyChanged();
            }
        }

        public IMetadataFileStructure SelectedFile
        {
            get { return _selectedFile; }
            set
            {
                _selectedFile = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<IMetadataFileStructure> Files
        {
            get { return _files; }
            set
            {
                _files = value;
                OnPropertyChanged();
                UpdateSummary();
                SetFocus();
            }
        }

        public string ActualPath
        {
            get { return _actualPath; }
            set
            {
                EvaluatePath(value);
                CurrentOperation = string.Empty;
                FilterFiles();
                OnPropertyChanged();
            }
        }

        public string DriveLetter
        {
            get { return _driveLetter; }
            set
            {
                if (value != null)
                {
                    _driveLetter = value;
                    ActualPath = _driveLetter;
                    OnPropertyChanged();
                }
            }
        }

        public ObservableCollection<DriveStruct> Drives
        {
            get { return _drives; }
            set
            {
                _drives = value;
                OnPropertyChanged();
            }
        }
        #endregion

        public void Notify(IAbstractFileStructure file)
        {
            if (file != null)
            {
                if (file.IsDirectory)
                    ActualPath = file.FullName;
                else
                    ActualPath = System.IO.Path.GetDirectoryName(file.FullName);
            }
        }
    }
}
