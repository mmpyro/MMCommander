using System;
using System.IO;
using System.Threading;

namespace Commander.Core
{
    // Watches one folder (not its subfolders) and calls changed() on the thread pool once the events settle.
    public sealed class FolderWatcher : IDisposable
    {
        private const int QuietMs = 500;
        private const int MaxMs = 2000;

        private readonly object _gate = new object();
        private readonly Action _changed;
        private readonly Action<string> _debug;
        private readonly Timer _timer;
        private FileSystemWatcher _watcher;
        private long? _first;
        private bool _disposed;

        public FolderWatcher(Action changed, Action<string> debug)
        {
            _changed = changed;
            _debug = debug;
            _timer = new Timer(_ => Fire());
        }

        // Milliseconds to wait after an event at `now`, when the first pending one came at `first`.
        public static int Delay(long first, long now) => (int)Math.Clamp(first + MaxMs - now, 0, QuietMs);

        public void Watch(string path)
        {
            lock (_gate)
            {
                if (_disposed || (_watcher != null && _watcher.Path == path)) return;
                Drop();
                if (!Directory.Exists(path)) return;
                FileSystemWatcher watcher = null;
                try
                {
                    watcher = new FileSystemWatcher(path)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
                    };
                    watcher.Created += (_, _) => Poke();
                    watcher.Deleted += (_, _) => Poke();
                    watcher.Changed += (_, _) => Poke();
                    watcher.Renamed += (_, _) => Poke();
                    watcher.Error += OnError;
                    _watcher = watcher;
                    watcher.EnableRaisingEvents = true;
                }
                catch (Exception ex)
                {
                    // e.g. a network drive or the Linux inotify limit: Ctrl+R still works.
                    watcher?.Dispose();
                    _watcher = null;
                    _debug("Cannot watch " + path + ": " + ex.Message);
                }
            }
        }

        public void Stop()
        {
            lock (_gate) Drop();
        }

        public void Poke()
        {
            lock (_gate)
            {
                if (_disposed) return;
                var now = Environment.TickCount64;
                _first ??= now;
                _timer.Change(Delay(_first.Value, now), Timeout.Infinite);
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                Drop();
                _disposed = true;
                _timer.Dispose();
            }
        }

        private void OnError(object sender, ErrorEventArgs e)
        {
            var error = e.GetException();
            // Events were lost, the watcher itself still works: list again.
            if (error is InternalBufferOverflowException)
            {
                Poke();
                return;
            }
            _debug("Stopped watching a folder: " + error.Message);
            lock (_gate)
                if (ReferenceEquals(sender, _watcher))
                    Drop();
            Poke();
        }

        private void Drop()
        {
            _watcher?.Dispose();
            _watcher = null;
        }

        private void Fire()
        {
            lock (_gate)
            {
                if (_disposed || _first == null) return;
                _first = null;
            }
            try
            {
                _changed();
            }
            catch (Exception ex)
            {
                _debug("Automatic refresh failed: " + ex.Message);
            }
        }
    }
}
