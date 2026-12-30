using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Commander;
using Commander.CommanderIO;
using Commander.Core;
using Commander.ViewModel;
using IOLib;
using IOLib.Comparators;
using LogLib;
using NUnit.Framework;
using ZipLib;
using File = System.IO.File;

namespace CommanderTest
{
    [TestFixture]
    public class ArchiveBrowseTest
    {
        private string _root, _zip, _out;

        [SetUp]
        public void Before()
        {
            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mmc-browse-" + Guid.NewGuid().ToString("N"))).FullName;
            _out = Directory.CreateDirectory(Path.Combine(_root, "out")).FullName;
            _zip = Path.Combine(_root, "a.zip");
            using var zip = ZipFile.Open(_zip, ZipArchiveMode.Create);
            foreach (var name in new[] { "docs/sub/deep.txt", "docs/read.md", "top.txt" })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(name);
            }
        }

        [TearDown]
        public void After() => Directory.Delete(_root, true);

        private static void Pump()
        {
            for (int i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
        }

        // Path, size, time and bytes of everything under the test folder.
        private string Snapshot() => string.Join("\n", Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories)
            .Where(p => !p.EndsWith("user.xml")).OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => Directory.Exists(p) ? p + "/" : p + " " + File.GetLastWriteTimeUtc(p).Ticks + " " + Convert.ToBase64String(File.ReadAllBytes(p))));

        [Test]
        public void VirtualPath_IsParsed_AndARealDirectoryWins()
        {
            Assert.That(ArchivePath.TryParse(Path.Combine(_zip, "docs", "sub"), out var archive, out var inner), Is.True);
            Assert.That((archive, inner), Is.EqualTo((_zip, "docs/sub")));
            Assert.That(ArchivePath.Is(_zip + Path.DirectorySeparatorChar), Is.True);
            Assert.That(ArchivePath.Is(_root), Is.False);
            Assert.That(ArchivePath.Is(Path.Combine(_root, "gone.zip", "x")), Is.False);
            Assert.That(ArchivePath.Is(Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "dir.zip")).FullName, "x")), Is.False);
        }

        [Test]
        public void List_ShowsOneFolder_WithParentFirst()
        {
            var list = ArchivePath.List(Path.Combine(_zip, "docs"));

            Assert.That(list.Select(f => f.Name), Is.EquivalentTo(new[] { "..", "sub", "read.md" }));
            Assert.That(list[0].FullName, Is.EqualTo(_zip));
            Assert.That(ArchivePath.List(_zip)[0].FullName, Is.EqualTo(_root));
            Assert.That(ArchivePath.List(Path.Combine(_zip, "nope")), Is.Null);
        }

        private (ProxyIO proxy, FakeDialogs dialogs, FakePanel panel) Proxy()
        {
            var factory = new MetaDataFileFactory();
            var fileSystem = new FileSystemManager(new FileManager(factory), new DriveManager(), new DirectoryManager(factory), new FileNameComparer());
            var dialogs = new FakeDialogs();
            var panel = new FakePanel { ActualPath = _zip };
            return (new ProxyIO(fileSystem, new StateMonitor(), dialogs) { Manager = panel }, dialogs, panel);
        }

        private Task Copy(ProxyIO proxy, params string[] names) => proxy.CopyFile(
            ArchivePath.List(_zip).Where(f => names.Contains(f.Name)).ToList(), new DirMetaDataStructure(_out));

        [Test]
        public async Task Copy_ExtractsMarkedEntries_AndRemovesTempFolder()
        {
            var (proxy, _, panel) = Proxy();

            await Copy(proxy, "docs", "top.txt");

            Assert.That(panel.Errors, Is.Empty);
            Assert.That(File.ReadAllText(Path.Combine(_out, "docs", "sub", "deep.txt")), Is.EqualTo("docs/sub/deep.txt"));
            Assert.That(File.Exists(Path.Combine(_out, "top.txt")), Is.True);
            Assert.That(Directory.GetFileSystemEntries(_out), Has.Length.EqualTo(2));
        }

        [Test]
        public async Task Copy_OntoExistingFile_Skip_KeepsIt()
        {
            var (proxy, dialogs, _) = Proxy();
            File.WriteAllText(Path.Combine(_out, "top.txt"), "old");

            await Copy(proxy, "top.txt");

            Assert.That(dialogs.ConflictQuestions, Is.EqualTo(1));
            Assert.That(File.ReadAllText(Path.Combine(_out, "top.txt")), Is.EqualTo("old"));
            Assert.That(Directory.GetFileSystemEntries(_out), Has.Length.EqualTo(1));
        }

        [Test]
        public async Task Copy_Encrypted_SaysToUseUnzip_AndLeavesNothing()
        {
            var (proxy, _, panel) = Proxy();
            var parameters = new ZipParameters(Path.Combine(_root, "enc"), "pw");
            new ZipAdapter().CompressFilesWithEncryption(parameters, _zip);
            var list = ArchivePath.List(ZipAdapter.ArchivePath(parameters)).Where(f => f.Name != "..").ToList();

            await proxy.CopyFile(list, new DirMetaDataStructure(_out));

            Assert.That(panel.Errors.Single(), Does.Contain("Ctrl+U"));
            Assert.That(Directory.GetFileSystemEntries(_out), Is.Empty);
        }

        private (Window window, MainVM vm, List<string> log) Open()
        {
            var logger = new ComplexLogger(new GUILogger());
            var vm = App.CreateMainVm(logger, Path.Combine(_root, "user.xml"));
            var log = new List<string>();
            logger.NotifyEvent += (_, message) => { lock (log) log.Add(message); };
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 700 };
            window.Show();
            vm.Io1.ActualPath = _root;
            vm.Io2.ActualPath = _out;
            Pump();
            return (window, vm, log);
        }

        private static void Enter(Window window, IOManager panel, string name)
        {
            panel.SelectedFile = panel.Files.Single(f => f.Name == name);
            var grid = window.GetVisualDescendants().OfType<DataGrid>().First();
            grid.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
        }

        [AvaloniaTest]
        public void Enter_BrowsesArchive_AndParentAndBackWork()
        {
            var (window, vm, _) = Open();
            var panel = vm.Io1;

            Enter(window, panel, "a.zip");
            Assert.That(panel.Files.Select(f => f.Name), Is.EqualTo(new[] { "..", "docs", "top.txt" }));
            Enter(window, panel, "docs");
            Assert.That(panel.ActualPath, Is.EqualTo(Path.Combine(_zip, "docs")));
            Assert.That(panel.Segments.Last().Name, Is.EqualTo("docs"));

            panel.ParentDirCommand.Execute(null);
            Pump();
            Assert.That(panel.ActualPath, Is.EqualTo(_zip));
            panel.BackCommand.Execute(null);
            Pump();
            Assert.That(panel.ActualPath, Is.EqualTo(Path.Combine(_zip, "docs")));
            panel.ForwardCommand.Execute(null);
            Pump();
            Enter(window, panel, "..");
            Assert.That(panel.ActualPath, Is.EqualTo(_root));
            Assert.That(panel.Files.Any(f => f.Name == "a.zip"), Is.True);
        }

        [AvaloniaTest]
        public void Enter_OnFileInsideArchive_IsRefused_AndPanelStays()
        {
            var (window, vm, log) = Open();
            Enter(window, vm.Io1, "a.zip");

            Enter(window, vm.Io1, "top.txt");

            Assert.That(vm.Io1.ActualPath, Is.EqualTo(_zip));
            Assert.That(vm.Io1.Files.Select(f => f.Name), Is.EqualTo(new[] { "..", "docs", "top.txt" }));
            Assert.That(log, Has.Some.Contains(ArchivePath.NotAvailable));
        }

        [AvaloniaTest]
        public void DamagedArchive_IsLogged_AndPanelStays()
        {
            var (window, vm, log) = Open();
            File.WriteAllText(Path.Combine(_root, "bad.zip"), "junk");
            vm.Io1.RefreshCommand.Execute(null);
            Pump();

            Enter(window, vm.Io1, "bad.zip");

            Assert.That(vm.Io1.ActualPath, Is.EqualTo(_root));
            Assert.That(log, Has.Some.Contains("Cannot open " + Path.Combine(_root, "bad.zip")));
        }

        // Dialogs and programs that have nothing to do with the panel's folder.
        private static readonly string[] Unrelated =
            { "settings", "keymap", "about", "checkUpdates", "openLog", "syntax", "chooseDir", "history", "bookmarks" };

        private static readonly string[] Refused =
        {
            "paste", "copyPaths", "open", "edit", "newFile", "copy", "copyHere", "rename", "move", "newFolder", "delete",
            "deletePermanent", "terminal", "zip", "unzip", "info", "runAsAdmin", "tree", "plugins", "search", "compare",
            "diff", "sync", "split", "join", "view", "batchRename",
        };

        [AvaloniaTest]
        public void EveryCommand_InsideArchive_ChangesNothingOnDisk()
        {
            var (_, vm, log) = Open();
            vm.Io1.ActualPath = vm.Io2.ActualPath = Path.Combine(_zip, "docs");
            Pump();
            var before = Snapshot();

            foreach (var command in CommandRegistry.All.Where(c => !Unrelated.Contains(c.Id)))
            {
                var inside = Path.Combine(_zip, "docs");
                if (vm.Io1.ActualPath != inside || vm.Io2.ActualPath != inside)
                {
                    vm.Io1.ActualPath = vm.Io2.ActualPath = inside;
                    Pump();
                }
                foreach (var panel in new[] { vm.Io1, vm.Io2 })
                {
                    panel.SelectAllCommand.Execute(null);
                    panel.SelectedFile = panel.Files.Single(f => f.Name == "read.md");
                }
                var icommand = command.Resolve(vm, vm.Io1);
                if (icommand == null || !icommand.CanExecute(null))
                    continue;
                log.Clear();

                icommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
                Dispatcher.UIThread.RunJobs();

                Assert.That(Snapshot(), Is.EqualTo(before), command.Id);
                if (Refused.Contains(command.Id))
                    Assert.That(log, Has.Some.Contains(ArchivePath.NotAvailable), command.Id);
            }
        }

        [AvaloniaTest]
        public void CopyOrDropIntoArchivePanel_IsRefused()
        {
            var (_, vm, log) = Open();
            File.WriteAllText(Path.Combine(_out, "real.txt"), "x");
            vm.Io1.ActualPath = _out;
            vm.Io2.ActualPath = _zip;
            Pump();
            vm.Io1.SelectedFile = vm.Io1.Files.Single(f => f.Name == "real.txt");
            var before = Snapshot();

            vm.Io1.CopyCommand.Execute(null);
            vm.Io1.MoveCommand.Execute(null);
            _ = vm.Io2.DropFiles(new[] { Path.Combine(_out, "real.txt") }, true);
            Pump();

            Assert.That(Snapshot(), Is.EqualTo(before));
            Assert.That(log.Count(m => m.Contains(ArchivePath.NotAvailable)), Is.EqualTo(3));
        }

        [Test]
        public void SavedArchivePath_IsKept_OrFallsBackWhenTheArchiveIsGone()
        {
            var user = Path.Combine(_root, "user.xml");
            var inside = Path.Combine(_zip, "docs");
            new ConfigReader(new ShortcutManager(), ConfigReader.DefaultConfigPath, user).SavePaths(inside, Path.Combine(_root, "gone.zip"));

            var config = new ConfigReader(new ShortcutManager(), ConfigReader.DefaultConfigPath, user);

            Assert.That(config.Io1, Is.EqualTo(inside));
            Assert.That(config.Io2, Is.EqualTo(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        }
    }
}
