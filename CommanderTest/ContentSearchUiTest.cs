using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Commander;
using Commander.Core;
using IOLib;
using LogLib;
using NUnit.Framework;
using Search;
using Search.ViewModel;

namespace CommanderTest
{
    // Never closes MainWindow: closing it saves the panel paths into the user's real Config.xml.
    [TestFixture]
    public class ContentSearchUiTest
    {
        private string _root, _other;

        [SetUp]
        public void Before()
        {
            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mmc-content-ui-" + Guid.NewGuid().ToString("N"))).FullName;
            _other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
            File.WriteAllText(Path.Combine(_other, "hit.txt"), "first\n  a needle here\n");
            File.WriteAllText(Path.Combine(_other, "miss.txt"), "nothing");
        }

        [TearDown]
        public void After() => Directory.Delete(_root, true);

        private static void PumpUntil(Func<bool> done)
        {
            var end = DateTime.UtcNow.AddSeconds(5);
            do { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
            while (!done() && DateTime.UtcNow < end);
            Dispatcher.UIThread.RunJobs();
        }

        [AvaloniaTest]
        public void CtrlF_SearchesTheActivePanel_ForTextOnly_AndGoesThere()
        {
            var vm = App.CreateMainVm(new ComplexLogger(new GUILogger()));
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 700 };
            window.Show();
            vm.Io1.ActualPath = _root;
            vm.Io2.ActualPath = _other;
            vm.ActivePanel = vm.Io2;
            PumpUntil(() => vm.Io2.Files != null && vm.Io2.Files.Any(f => f.Name == "hit.txt"));

            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.None, null);
            PumpUntil(() => window.OwnedWindows.OfType<SearchWindow>().Any());
            var search = window.OwnedWindows.OfType<SearchWindow>().Single();
            try
            {
                T Find<T>(Func<T, bool> where) where T : Control => search.GetVisualDescendants().OfType<T>().First(where);
                PumpUntil(() => search.GetVisualDescendants().OfType<TextBox>().Any(t => t.Name == "TextPhraseBox"));
                Find<TextBox>(t => t.Name == "TextPhraseBox").Text = "NEEDLE";
                search.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                ListBox Results() => search.GetVisualDescendants().OfType<ListBox>().FirstOrDefault();
                PumpUntil(() => Results()?.ItemCount > 0 && !((SearchVm)Results().DataContext).IsRunning);

                var results = (SearchVm)Results().DataContext;
                Assert.That(results.Parameters.StartDirectoryPath, Is.EqualTo(_other));
                Assert.That(results.Status, Is.EqualTo("1 file found"));
                Assert.That(search.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text),
                    Does.Contain("line 2").And.Contain("a needle here"));
                var shots = Environment.GetEnvironmentVariable("MMC_SCREENSHOTS");
                if (!string.IsNullOrEmpty(shots))
                    search.CaptureRenderedFrame()?.Save(Path.Combine(shots, "content-results.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

                vm.Io2.ActualPath = _root;
                results.SelectedFile = results.Files.Single();
                results.SelectCommand.Execute(null);
                Assert.That((vm.Io2.ActualPath, vm.Io1.ActualPath), Is.EqualTo((_other, _root)));

                results.NavigationCommand.Execute(null);
                PumpUntil(() => search.GetVisualDescendants().OfType<TextBox>().Any(t => t.Name == "TextPhraseBox"));
                if (!string.IsNullOrEmpty(shots))
                    search.CaptureRenderedFrame()?.Save(Path.Combine(shots, "content-options.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            finally
            {
                search.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
    }
}
