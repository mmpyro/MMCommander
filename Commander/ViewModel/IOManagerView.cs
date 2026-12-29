using System.Linq;
using System.Windows.Input;
using Commander.Core;
using Commander.View;

namespace Commander.ViewModel
{
    public partial class IOManager
    {
        public ICommand ViewCommand { get; set; }

        // F3: the built-in viewer for a file; a folder opens as before.
        private void View()
        {
            var file = SelectedFile;
            if (file == null) return;
            if (file.IsDirectory)
            {
                _proxy.Run(file);
                return;
            }
            var files = Files.Where(f => !f.IsDirectory).Select(f => f.FullName).ToList();
            var index = files.IndexOf(file.FullName);
            // The cursor file can already be gone from a refreshed listing.
            if (index < 0)
            {
                files.Insert(0, file.FullName);
                index = 0;
            }
            var folder = ActualPath;
            var vm = new ViewerVM(files, index, _logger, path =>
                Shell.TryRun(Shell.Resolve(AppSettings.Current.EditorCommand, Shell.EditorDefault(_configReader)), path, folder, _logger));
            WindowHost.Show(() => new ViewerWindow(vm));
        }
    }
}
