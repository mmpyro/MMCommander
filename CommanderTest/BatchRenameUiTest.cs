using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Commander.CommanderIO;
using Commander.Core;
using Commander.View;
using IOLib;
using IOLib.Comparators;
using NUnit.Framework;

namespace CommanderTest
{
    public class BatchRenameUiTest
    {
        private string _dir;

        [SetUp]
        public void SetUp() =>
            _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mmc-batchui-" + Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        [AvaloniaTest]
        public void Window_PreviewsAndEnablesRename()
        {
            var items = new[] { new RenameItem("a.txt", false), new RenameItem("b.txt", false) };
            var window = new BatchRenameWindow(items, new[] { "a.txt", "b.txt", "c.txt" });
            window.Show();
            var button = window.FindControl<Button>("RenameButton");
            var template = window.FindControl<TextBox>("TemplateBox");
            var list = window.FindControl<ListBox>("PreviewList");
            Assert.That(button.IsEnabled, Is.False, "nothing changes yet");

            template.Text = "c.[E]";
            Dispatcher.UIThread.RunJobs();
            Assert.That(button.IsEnabled, Is.False, "conflict");
            Assert.That(list.ItemsSource.Cast<RenameRow>().All(r => r.Reason != null), Is.True);

            window.FindControl<CheckBox>("RegexBox").IsChecked = true;
            window.FindControl<TextBox>("FindBox").Text = "(";
            Dispatcher.UIThread.RunJobs();
            Assert.That(button.IsEnabled, Is.False, "invalid regex");

            window.FindControl<TextBox>("FindBox").Text = "";
            template.Text = "new_[N].[E]";
            Dispatcher.UIThread.RunJobs();
            Assert.That(button.IsEnabled, Is.True);
            Assert.That(list.ItemsSource.Cast<RenameRow>().Select(r => r.NewName), Is.EqualTo(new[] { "new_a.txt", "new_b.txt" }));

            var frame = window.CaptureRenderedFrame();
            var shots = Environment.GetEnvironmentVariable("MMC_SCREENSHOTS");
            if (!string.IsNullOrEmpty(shots))
                frame.Save(Path.Combine(shots, "BatchRename.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            window.Close();
        }

        private (ProxyIO, FakeDialogs, FakePanel, List<IMetadataFileStructure>) Proxy(params string[] names)
        {
            var files = names.Select(name =>
            {
                var path = Path.Combine(_dir, name);
                File.WriteAllText(path, name);
                return (IMetadataFileStructure)new FileMetaDataStructure(path);
            }).ToList();
            var dialogs = new FakeDialogs();
            var panel = new FakePanel { ActualPath = _dir };
            var factory = new MetaDataFileFactory();
            var fileSystem = new FileSystemManager(new FileManager(factory), new DriveManager(), new DirectoryManager(factory), new FileNameComparer());
            var proxy = new ProxyIO(fileSystem, new StateMonitor(), dialogs) { Manager = panel };
            return (proxy, dialogs, panel, files);
        }

        [Test]
        public async Task BatchRename_RenamesWhatTheDialogReturns()
        {
            var (proxy, dialogs, panel, files) = Proxy("a", "b");
            dialogs.BatchRenameAnswer = items => new[] { new RenameRow("a", "b"), new RenameRow("b", "a") };
            await proxy.BatchRename(files);
            Assert.That(panel.Errors, Is.Empty);
            Assert.That(File.ReadAllText(Path.Combine(_dir, "a")), Is.EqualTo("b"));
            Assert.That(File.ReadAllText(Path.Combine(_dir, "b")), Is.EqualTo("a"));
        }

        [Test]
        public async Task BatchRename_CancelChangesNothing_AndFailureIsLogged()
        {
            var (proxy, dialogs, panel, files) = Proxy("a", "taken");
            await proxy.BatchRename(files.Take(1));
            Assert.That(File.Exists(Path.Combine(_dir, "a")), Is.True);

            dialogs.BatchRenameAnswer = items => new[] { new RenameRow("a", "taken") };
            await proxy.BatchRename(files.Take(1));
            Assert.That(File.ReadAllText(Path.Combine(_dir, "a")), Is.EqualTo("a"));
            Assert.That(File.ReadAllText(Path.Combine(_dir, "taken")), Is.EqualTo("taken"));
            Assert.That(panel.Errors, Is.Not.Empty);
        }
    }
}
