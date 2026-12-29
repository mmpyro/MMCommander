using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using Commander.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IOLib;
using LogLib;

namespace Search.ViewModel
{
    public class SearchVm : ObservableObject
    {
        private IAbstractFileStructure _selectedFile;
        private bool _isRunning;
        private string _status = "";
        private readonly ILogger _logger;
        private CancellationTokenSource _search;

        // back: returns to the settings page. Thread.Abort is gone (throws on .NET 10), so searches stop via a token (BUG-26).
        public SearchVm(ILogger logger, IFileNotifier fileNotifier, Action back)
        {
            _logger = logger;
            NavigationCommand = new RelayCommand(() =>
            {
                _search?.Cancel();
                back();
            });
            StartCommand = new AsyncRelayCommand(StartSearch);
            StopCommand = new RelayCommand(() => _search?.Cancel());
            SelectCommand = new RelayCommand(() =>
            {
                if (fileNotifier != null && _selectedFile != null)
                    fileNotifier.Notify(_selectedFile);
            });
        }

        public SearchParameters Parameters { get; set; }

        private async Task StartSearch()
        {
            if (Parameters == null)
                return;
            var search = _search = new CancellationTokenSource();
            // The worker only queues; the timer moves results and progress to the UI at most 10 times a second.
            var found = new ConcurrentQueue<IAbstractFileStructure>();
            int checkedFiles = 0;
            void Flush()
            {
                while (found.TryDequeue(out var file))
                    Files.Add(file);
            }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                if (search != _search)
                    return;
                Flush();
                int count = Volatile.Read(ref checkedFiles);
                Status = count == 1 ? "Searching… 1 file checked" : "Searching… " + count + " files checked";
            };
            Files.Clear();
            Status = "Searching…";
            IsRunning = true;
            string error = null;
            try
            {
                var parameters = Parameters;
                timer.Start();
                await Task.Run(() =>
                {
                    var directoryManager = new DirectoryManager(new FileFactory());
                    directoryManager.OnFindFile += found.Enqueue;
                    directoryManager.OnFileChecked += count => Volatile.Write(ref checkedFiles, count);
                    directoryManager.SearchFiles(parameters, search.Token);
                }, search.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (System.IO.PathTooLongException)
            {
            }
            catch (Exception ex)
            {
                error = "[Error]: " + ex.Message;
                _logger.Error(ex);
            }
            finally
            {
                timer.Stop();
                // A stopped search that a newer one replaced must not touch the new results.
                if (search == _search)
                {
                    Flush();
                    // Set once, here only (BUG-14: it used to be toggled twice).
                    IsRunning = false;
                    Status = error ?? (Files.Count == 1 ? "1 file found" : Files.Count + " files found");
                }
            }
        }

        #region Property
        public bool IsRunning
        {
            get { return _isRunning; }
            set { SetProperty(ref _isRunning, value); }
        }

        public ObservableCollection<IAbstractFileStructure> Files { get; } = new ObservableCollection<IAbstractFileStructure>();

        public IAbstractFileStructure SelectedFile
        {
            get { return _selectedFile; }
            set { SetProperty(ref _selectedFile, value); }
        }

        public string Status
        {
            get { return _status; }
            set { SetProperty(ref _status, value); }
        }
        #endregion

        public ICommand NavigationCommand { get; set; }
        public ICommand StartCommand { get; set; }
        public ICommand StopCommand { get; set; }
        public ICommand SelectCommand { get; set; }
    }
}
