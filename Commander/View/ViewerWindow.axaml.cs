using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Commander.ViewModel;

namespace Commander.View
{
    public partial class ViewerWindow : DialogWindow
    {
        private readonly ViewerVM _vm;

        public ViewerWindow(ViewerVM vm)
        {
            InitializeComponent();
            CanResize = true;
            DataContext = _vm = vm;
            Title = vm.Name;
            CloseButton.Click += (_, _) => Close();
            EndButton.Click += (_, _) => Run(vm.ToggleEnd);
            // Tunnel: the list and the find box would eat Enter, arrows and Escape first.
            AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ViewerVM.CursorIndex) && vm.CursorIndex >= 0)
                    RowList.ScrollIntoView(vm.CursorIndex);
            };
            Opened += (_, _) => Run(vm.Load);
            Closed += (_, _) => vm.Dispose();
        }

        // Loads the file (or view) and then gives the list the keyboard again.
        private async void Run(System.Func<System.Threading.Tasks.Task> load)
        {
            await load();
            Title = _vm.Name;
            Dispatcher.UIThread.Post(() =>
            {
                if (!FindBox.IsFocused) FocusList();
            }, DispatcherPriority.Loaded);
        }

        private void FocusList()
        {
            if (!(RowList.ContainerFromIndex(_vm.CursorIndex)?.Focus() ?? false))
                RowList.Focus();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            bool finding = FindBox.IsFocused;
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Escape when finding:
                    FindBox.IsVisible = false;
                    FocusList();
                    break;
                case Key.Escape or Key.F3 when e.KeyModifiers == KeyModifiers.None:
                    Close();
                    break;
                case Key.Down when alt:
                    Run(() => _vm.Step(1));
                    break;
                case Key.Up when alt:
                    Run(() => _vm.Step(-1));
                    break;
                case Key.F when ctrl:
                    FindBox.IsVisible = true;
                    FindBox.Focus();
                    FindBox.SelectAll();
                    break;
                case Key.Enter when FindBox.IsVisible:
                    _vm.Find(FindBox.Text, !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                    break;
                case Key.F4 when e.KeyModifiers == KeyModifiers.None:
                    _vm.Edit();
                    break;
                case Key.H when !finding && e.KeyModifiers == KeyModifiers.None:
                    Run(_vm.ToggleHex);
                    break;
                default:
                    e.Handled = false;
                    break;
            }
        }
    }
}
