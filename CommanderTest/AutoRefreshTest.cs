using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Commander;
using Commander.CommanderIO;
using Commander.Core;
using Commander.ViewModel;
using LogLib;
using NUnit.Framework;
using File = System.IO.File;

namespace CommanderTest
{
    [TestFixture]
    public class FolderWatcherTest
    {
        [TestCase(0, 0, 500)]
        [TestCase(0, 300, 500)]
        [TestCase(0, 1800, 200)]
        [TestCase(0, 2500, 0)]
        public void Delay_WaitsForQuiet_ButNeverPastTheCap(int first, int now, int expected)
        {
            Assert.That(FolderWatcher.Delay(first, now), Is.EqualTo(expected));
        }

        [Test]
        public void ManyPokes_FireOnce()
        {
            int fired = 0;
            using var watcher = new FolderWatcher(() => Interlocked.Increment(ref fired), _ => { });
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 50; i++) watcher.Poke();
            while (Volatile.Read(ref fired) == 0 && clock.Elapsed.TotalSeconds < 10) Thread.Sleep(10);
            // Every poke happened before the first fire, so nothing is left pending.
            Assert.That(fired, Is.EqualTo(1));
        }

        [Test]
        public void Watch_MissingFolder_IsIgnored()
        {
            using var watcher = new FolderWatcher(() => { }, _ => { });
            Assert.DoesNotThrow(() => watcher.Watch(Path.Combine(Path.GetTempPath(), "mmc-none-" + Guid.NewGuid().ToString("N"))));
        }
    }

    [TestFixture]
    public class AutoRefreshTest
    {
        private string _temp, _root;
        private Window _window;
        private MainVM _vm;

        [SetUp]
        public void Before()
        {
            _temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mmc-auto-" + Guid.NewGuid().ToString("N"))).FullName;
            _root = Directory.CreateDirectory(Path.Combine(_temp, "root")).FullName;
            foreach (var name in new[] { "a.txt", "b.txt", "c.txt", "d.txt" })
                File.WriteAllText(Path.Combine(_root, name), "x");
            Directory.CreateDirectory(Path.Combine(_root, "sub"));
        }

        [TearDown]
        public void After()
        {
            _window?.Close();
            _window = null;
            Directory.Delete(_temp, true);
        }

        private static void PumpUntil(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                if (clock.Elapsed.TotalSeconds > 15) Assert.Fail("Timed out");
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            Dispatcher.UIThread.RunJobs();
        }

        private IOManager Open()
        {
            _vm = App.CreateMainVm(new ComplexLogger(new GUILogger()), Path.Combine(_temp, "Config.xml"));
            _window = new MainWindow { DataContext = _vm, Width = 1200, Height = 700 };
            _window.Show();
            _vm.Io1.ActualPath = _root;
            PumpUntil(() => Names(_vm.Io1).Contains("d.txt"));
            return _vm.Io1;
        }

        private static string[] Names(IOManager panel) => panel.Files?.Select(f => f.Name).ToArray() ?? new string[0];
        private static IMetadataFileStructure Item(IOManager panel, string name) => panel.Files.Single(f => f.Name == name);
        private string In(string name) => Path.Combine(_root, name);

        private void Reload(IOManager panel)
        {
            var task = panel.AutoReload();
            PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        [AvaloniaTest]
        public void ExternalChanges_ShowUpByThemselves()
        {
            var panel = Open();
            File.WriteAllText(In("new.txt"), "");
            PumpUntil(() => Names(panel).Contains("new.txt"));
            File.Move(In("new.txt"), In("renamed.txt"));
            PumpUntil(() => Names(panel).Contains("renamed.txt") && !Names(panel).Contains("new.txt"));
            File.Delete(In("renamed.txt"));
            PumpUntil(() => !Names(panel).Contains("renamed.txt"));
        }

        [AvaloniaTest]
        public void Reload_KeepsMarksCursorStatusHistoryAndFocus()
        {
            var panel = Open();
            panel.SortBy("Name"); // descending
            Dispatcher.UIThread.RunJobs();
            Item(panel, "b.txt").SelectFile();
            panel.SelectedFile = Item(panel, "c.txt");
            var grid = _window.GetVisualDescendants().OfType<DataGrid>().First();
            grid.Focus();
            panel.CurrentOperation = "status";
            var back = panel.ActiveTab.Back.Count;
            var files = panel.Files;

            File.WriteAllText(In("b.txt"), "changed");
            File.WriteAllText(In("aa.txt"), "");
            Reload(panel);

            Assert.Multiple(() =>
            {
                Assert.That(panel.Files, Is.SameAs(files), "edited in place, so the grid keeps its scroll position");
                Assert.That(Names(panel), Is.EqualTo(new[] { "..", "sub", "d.txt", "c.txt", "b.txt", "aa.txt", "a.txt" }));
                Assert.That(Item(panel, "b.txt").IsSelected(), Is.True);
                Assert.That(Item(panel, "b.txt").Size, Is.EqualTo(7));
                Assert.That(panel.SelectedFile.Name, Is.EqualTo("c.txt"));
                Assert.That(grid.SelectedItem, Is.SameAs(panel.SelectedFile));
                Assert.That(panel.CurrentOperation, Is.EqualTo("status"));
                Assert.That(panel.ActiveTab.Back.Count, Is.EqualTo(back));
                Assert.That(grid.IsKeyboardFocusWithin, Is.True);
                Assert.That(panel.SelectionText, Does.StartWith("1 selected"));
            });
        }

        [AvaloniaTest]
        public void Reload_CursorFileGone_TakesTheSameRow()
        {
            var panel = Open();
            panel.SelectedFile = Item(panel, "b.txt");
            File.Delete(In("b.txt"));
            Reload(panel);
            Assert.That(panel.SelectedFile.Name, Is.EqualTo("c.txt"));

            panel.SelectedFile = Item(panel, "d.txt");
            File.Delete(In("d.txt"));
            Reload(panel);
            Assert.That(panel.SelectedFile.Name, Is.EqualTo("c.txt"));
        }

        [AvaloniaTest]
        public void Reload_NothingChanged_KeepsTheSameItems()
        {
            var panel = Open();
            var items = panel.Files.ToArray();
            Reload(panel);
            Assert.That(panel.Files.Zip(items, ReferenceEquals), Is.All.True);
        }

        [AvaloniaTest]
        public void Reload_FolderSize_KeptOnlyWhileTheFolderIsUnchanged()
        {
            var panel = Open();
            Item(panel, "sub").MetaData.FolderSize = 42;
            File.WriteAllText(In("e.txt"), "");
            Reload(panel);
            Assert.That(Item(panel, "sub").MetaData.FolderSize, Is.EqualTo(42));

            File.WriteAllText(Path.Combine(_root, "sub", "inner.txt"), "");
            Directory.SetLastWriteTime(In("sub"), new DateTime(2001, 1, 1));
            Reload(panel);
            Assert.That(Item(panel, "sub").MetaData.FolderSize, Is.Null);
        }

        [AvaloniaTest]
        public void Reload_SortedBySize_KeepsFoldersInSizeOrder()
        {
            Directory.CreateDirectory(In("asub"));
            var panel = Open();
            Item(panel, "asub").MetaData.FolderSize = 1000;
            Item(panel, "sub").MetaData.FolderSize = 5;
            panel.SortBy("Size");
            Assert.That(Names(panel).Take(3), Is.EqualTo(new[] { "..", "sub", "asub" }));

            File.WriteAllText(In("e.txt"), "");
            Reload(panel);
            Assert.That(Names(panel), Does.Contain("e.txt"));
            Assert.That(Names(panel).Take(3), Is.EqualTo(new[] { "..", "sub", "asub" }));
        }

        [AvaloniaTest]
        public void Reload_FolderDeleted_LeavesThePanel()
        {
            var panel = Open();
            var before = Names(panel);
            Directory.Delete(_root, true);
            Reload(panel);
            Assert.That(Names(panel), Is.EqualTo(before));
        }

        [AvaloniaTest]
        public void Setting_Off_StopsFollowing_On_CatchesUp()
        {
            var panel = Open();
            AppSettings.Current.AutoRefresh = false;
            File.WriteAllText(In("while-off.txt"), "");
            var other = _vm.Io2;
            other.ActualPath = _root;
            PumpUntil(() => Names(other).Contains("while-off.txt"));
            Assert.That(Names(panel), Does.Not.Contain("while-off.txt"));

            AppSettings.Current.AutoRefresh = true;
            PumpUntil(() => Names(panel).Contains("while-off.txt"));
        }

        [AvaloniaTest]
        public void Reload_WaitsWhileAnOperationHoldsTheLock()
        {
            var panel = Open();
            using var release = new ManualResetEventSlim();
            using var started = new ManualResetEventSlim();
            var job = _vm.Jobs.Enqueue(new TransferJob("Copy", _root, _ => { started.Set(); release.Wait(TimeSpan.FromSeconds(30)); }));
            PumpUntil(() => started.IsSet);
            File.WriteAllText(In("during.txt"), "");
            Reload(panel);
            Assert.That(Names(panel), Does.Not.Contain("during.txt"));

            release.Set();
            PumpUntil(() => job.IsCompleted && Names(panel).Contains("during.txt"));
        }

        [AvaloniaTest]
        public void Reload_Thumbnails_KeepFocusWhenTheCursorTileIsReplaced()
        {
            var panel = Open();
            panel.ViewIndex = 1;
            panel.SelectedFile = Item(panel, "c.txt");
            var list = _window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "ThumbList");
            PumpUntil(() => list.ContainerFromItem(panel.SelectedFile) != null);
            list.ContainerFromItem(panel.SelectedFile).Focus();

            File.WriteAllText(In("c.txt"), "changed");
            Reload(panel);
            PumpUntil(() => list.IsKeyboardFocusWithin);
            Assert.That(panel.SelectedFile.Size, Is.EqualTo(7));
        }

        [Test]
        public void Setting_DefaultsOn_AndIsSaved()
        {
            var settings = new AppSettings();
            Assert.That(settings.AutoRefresh, Is.True);
            settings.AutoRefresh = false;
            Assert.That(settings.Clone().AutoRefresh, Is.False);
        }
    }
}
