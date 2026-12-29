using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Input;
using Commander.CommanderIO;
using Commander.Core;
using Commander.View;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using IOLib;
using IOLinq;
using LogLib;
using Commander.Messages;

namespace Commander.ViewModel
{
    public partial class IOManager
    {
        private readonly ILogger _logger;
        private readonly IPathResolver _pathResolver;
        private ObservableCollection<IMetadataFileStructure> _files;
        private ObservableCollection<DriveStruct> _drives;
        private string _actualPath;
        private readonly IFileSystemManager _fileManager;
        private readonly SyntaxParser _syntaxParser;
        private IMetadataFileStructure _selectedFile;
        private string _driveLetter;
        private string _currentOperation;
        private readonly IHistoryManager _historyManager;
        private readonly IConfigReader _configReader;
        private readonly IShortcutManager _shortcutManager;
        private readonly IPluginManager _pluginManager;
        private readonly IDialogService _dialogs;
        private IOManager _secondManager;
        private string _filter;
        private bool _hideHidden;
        private string _sortColumn = "Name";
        private bool _sortDescending;
        private readonly IMessenger _messanger = WeakReferenceMessenger.Default;
        private IProxyIO _proxy;
        private ManagerType _type;
        private bool _focus;
        // Cancelled whenever a newer listing or filter starts, so a slow old result never replaces a newer one (BUG-11).
        private CancellationTokenSource _listing = new CancellationTokenSource();

        public IOManager(ManagerType type,string actualPath, IFileSystemManager fileManager, SyntaxParser syntaxParser, 
            IHistoryManager historyManager, IConfigReader configReader, 
            IPluginManager pluginManager, ILogger logger, IPathResolver pathResolver, IProxyIO proxy, IDialogService dialogs)
        {
            _proxy = proxy;
            _proxy.Manager = this;
            _type = type;
            _actualPath = actualPath;
            _fileManager = fileManager;
            _syntaxParser = syntaxParser;
            _historyManager = historyManager;
            _configReader = configReader;
            _shortcutManager = _configReader.ShortcutManager;
            _pluginManager = pluginManager;
            _logger = logger;
            _pathResolver = pathResolver;
            _dialogs = dialogs;
            ChooseDirCommand = new AsyncRelayCommand(ChooseDirectory);
            RootDirCommand = new RelayCommand(() => { if (Directory.Exists(ActualPath) || ArchivePath.Is(ActualPath)) ActualPath = Path.GetPathRoot(Path.GetFullPath(ActualPath)); });
            ParentDirCommand = new RelayCommand(() =>
            {
                var dir = Directory.Exists(ActualPath) || ArchivePath.Is(ActualPath)
                    ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(ActualPath))) : null;
                if (dir != null)
                    ActualPath = dir;
            });
            // Concurrent: F5 again while a copy runs adds another job to the queue.
            var concurrent = AsyncRelayCommandOptions.AllowConcurrentExecutions;
            DeleteFileCommand = new AsyncRelayCommand(LocalAsync(() => _proxy.DeleteFile(SelectedFiles())), concurrent);
            DeletePermanentCommand = new AsyncRelayCommand(LocalAsync(() => _proxy.DeleteFile(SelectedFiles(), permanent: true)), concurrent);
            CurrentOperation = string.Empty;
            CreateDirCommand = new AsyncRelayCommand(LocalAsync(_proxy.CreateDirectory));
            CreateFileCommand = new AsyncRelayCommand(LocalAsync(_proxy.CreateFile));
            ZipCommand = new AsyncRelayCommand(LocalAsync(_proxy.ZipFiles));
            EnterIntoDirCommand = new RelayCommand(EnterIntoDir);
            RunFileCommand = new RelayCommand(Local(() => _proxy.Run(SelectedFile)));
            ViewCommand = new RelayCommand(Local(View));
            RunAsAdminCommand = new RelayCommand(Local(() => _proxy.RunAsAdmin(SelectedFile)));
            NotepadCommand = new RelayCommand(Local(() => Shell.TryRun(Shell.Resolve(AppSettings.Current.EditorCommand, Shell.EditorDefault(_configReader)), SelectedFile.FullName, ActualPath, _logger)));
            AddShortCutsCommand = new RelayCommand(() => _shortcutManager.Add(ActualPath));
            
            RefreshDriveCommand = new RelayCommand(() =>
            {
                LoadDrivers();
                _secondManager.LoadDrivers();
            });

            // Stop first: a folder deleted and created again needs a new watcher.
            RefreshCommand = new RelayCommand(() => { _watcher.Stop(); FilterFiles(); });
            ReverseSelectionCommand = new RelayCommand(ReversFileSelection);
            // Null when nothing is selected; the command then does nothing (BUG-33).
            SelectCommand = new RelayCommand<System.Collections.IList>(items =>
            {
                if (items == null)
                    return;
                foreach (IMetadataFileStructure item in items)
                {
                    item.SelectFile();
                    if (item.IsDirectory && item.Name != ".." && item.IsSelected() && item.MetaData.FolderSize == null && AppSettings.Current.FolderSizes && item is not ArchiveEntryStructure)
                        ComputeFolderSize(item);
                }
                CountSelectedFiles();
            });
            SelectAllCommand = new RelayCommand(SelectAllFiles);
            SelectTypeCommand = new RelayCommand(SelectByType);
            ToggleHiddenCommand = new RelayCommand(() => HideHidden = !HideHidden);
            SortByNameCommand = new RelayCommand(() => SortBy("Name"));
            SortByExtCommand = new RelayCommand(() => SortBy("Ext"));
            SortBySizeCommand = new RelayCommand(() => SortBy("Size"));
            SortByModifiedCommand = new RelayCommand(() => SortBy("Modified"));
            // Copying out of an archive is allowed, into one is not.
            CopyCommand = new AsyncRelayCommand(() =>
            {
                if (!_secondManager.InArchive) return _proxy.CopyFile(SelectedFiles(), SeccondManagerCurrentDir);
                Refuse();
                return System.Threading.Tasks.Task.CompletedTask;
            }, concurrent);
            CopyHereCommand = new AsyncRelayCommand(LocalAsync(() => _proxy.CopyFile(SelectedFiles(), CurrentDir, ConflictPolicy.KeepBoth)), concurrent);
            MoveCommand = new AsyncRelayCommand(LocalAsync(() =>
            {
                if (!_secondManager.InArchive) return _proxy.MoveFile(SelectedFiles(), SeccondManagerCurrentDir);
                Refuse();
                return System.Threading.Tasks.Task.CompletedTask;
            }), concurrent);
            ShowSortcutsCommand = new AsyncRelayCommand(ShowShortcutsWindow);
            HistoryCommand = new AsyncRelayCommand(ShowHistory);
            ConsoleRunCommand = new RelayCommand(Local(() => Shell.TryRun(Shell.Resolve(AppSettings.Current.TerminalCommand, Shell.TerminalDefault(_configReader)), ActualPath, ActualPath, _logger)));
            InfoCommand = new RelayCommand(Local(() => WindowHost.Show(() => new InfoWindow(SelectedFile))));
            RenameCommand = new AsyncRelayCommand(LocalAsync(() => _proxy.RenameFile(SelectedFile)));
            BatchRenameCommand = new AsyncRelayCommand(LocalAsync(() => _proxy.BatchRename(SelectedFiles())));
            UnZipCommand = new AsyncRelayCommand(LocalAsync(_proxy.UnZipFiles));
            PluginCommand = new RelayCommand(Local(ShowPluginWindow));
            SwitchFocusCommand = new RelayCommand(SwitchFocus);
            TreeWindowCommand = new RelayCommand(Local(ShowTreeWindow));
            CopyToClipboardCommand = new AsyncRelayCommand(LocalAsync(() => _dialogs.SetClipboardFiles(SelectedFiles().Select(t => t.FullName))));
            PasteToClipboardCommand = new AsyncRelayCommand(LocalAsync(() => _proxy.PasteFromClipboard(CurrentDir)));

            _messanger.Register<FocusMessage>(this, (_, msg) =>
                IsActive = msg.ManagerName.Equals(_type.ToString(), StringComparison.OrdinalIgnoreCase));
            _messanger.Register<RefreshMessage>(this, (_, _) => Refresh());

            InitWatcher();
            InitTabs(_actualPath);
            LoadDrivers();
            Refresh();
        }

        #region ICommand
        public ICommand ChooseDirCommand { get; set; }
        public ICommand RootDirCommand { get; set; }
        public ICommand ParentDirCommand { get; set; }
        public ICommand DeleteFileCommand { get; set; }
        public ICommand CreateDirCommand { get; set; }
        public ICommand CreateFileCommand { get; set; }
        public ICommand EnterIntoDirCommand { get; set; }
        public ICommand RunFileCommand { get; set; }
        public ICommand NotepadCommand { get; set; }
        public ICommand CopyCommand { get; set; }
        public ICommand MoveCommand { get; set; }
        public ICommand SelectCommand { get; set; }
        public ICommand ReverseSelectionCommand { get; set; }
        public ICommand SelectAllCommand { get; set; }
        public ICommand SelectTypeCommand { get; set; }
        public ICommand RefreshDriveCommand { get; set; }
        public ICommand RefreshCommand { get; set; }
        public ICommand SortByNameCommand { get; set; }
        public ICommand SortByExtCommand { get; set; }
        public ICommand SortBySizeCommand { get; set; }
        public ICommand SortByModifiedCommand { get; set; }
        public ICommand ZipCommand { get; set; }
        public ICommand RunAsAdminCommand { get; set; }
        public ICommand AddShortCutsCommand { get; set; }
        public ICommand ShowSortcutsCommand { get; set; }
        public ICommand HistoryCommand { get; set; }
        public ICommand ConsoleRunCommand { get; set; }
        public ICommand InfoCommand { get; set; }
        public ICommand RenameCommand { get; set; }
        public ICommand UnZipCommand { get; set; }
        public ICommand BatchRenameCommand { get; set; }
        public ICommand PluginCommand { get; set; }
        public ICommand SwitchFocusCommand { get; set; }
        public ICommand TreeWindowCommand { get; set; }
        public ICommand CopyToClipboardCommand { get; set; }
        public ICommand PasteToClipboardCommand { get; set; }
        public ICommand ToggleHiddenCommand { get; set; }
        public ICommand CopyHereCommand { get; set; }
        public ICommand DeletePermanentCommand { get; set; }
        #endregion

    }
}