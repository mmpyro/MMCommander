using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Commander;
using Commander.CommanderIO;
using Commander.Core;
using Commander.View;
using ViewerLine = Commander.ViewModel.ViewerLine;
using ViewerVM = Commander.ViewModel.ViewerVM;
using LogLib;
using NUnit.Framework;

namespace CommanderTest
{
    public class ViewerTest
    {
        private string _dir;
        private string _edited;

        [SetUp]
        public void Before() => _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mmc-view-" + Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void After() => Directory.Delete(_dir, true);

        private string Make(string name, byte[] bytes)
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private string Make(string name, string text) => Make(name, System.Text.Encoding.UTF8.GetBytes(text));

        // A real PNG, wider than the decode cap when asked to.
        private string MakePng(string name, int width, int height)
        {
            var path = Path.Combine(_dir, name);
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
            bitmap.Save(path, PngBitmapEncoderOptions.Default);
            return path;
        }

        private ViewerVM Vm(params string[] files) => new ViewerVM(files, 0, new ComplexLogger(new GUILogger()), p => _edited = p);

        private static void PumpUntil(Func<bool> done)
        {
            var end = DateTime.UtcNow.AddSeconds(10);
            while (!done() && DateTime.UtcNow < end) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
            Dispatcher.UIThread.RunJobs();
            Assert.That(done(), Is.True, "timed out");
        }

        private static void Load(ViewerVM vm)
        {
            var task = vm.Load();
            PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        private static string[] Rows(ViewerVM vm) => vm.Rows.Cast<ViewerLine>().Select(l => l.Text).ToArray();

        [AvaloniaTest]
        public void PicksTheModeByContent_AndHSwitches()
        {
            var vm = Vm(Make("a.log", "one\ntwo"), Make("b.bin", new byte[] { 0, 1, 65 }), MakePng("c.png", 20, 10), Make("d.png", "not a png"));
            Load(vm);
            Assert.That(Rows(vm), Is.EqualTo(new[] { "one", "two" }));
            vm.ToggleHex().Wait(0);
            PumpUntil(() => !vm.IsLoading);
            Assert.That(Rows(vm)[0], Does.StartWith("00000000  6f 6e 65"));

            vm.Step(1).Wait(0);
            PumpUntil(() => !vm.IsLoading);
            Assert.That(Rows(vm)[0], Does.StartWith("00000000  00 01 41"));

            vm.Step(1).Wait(0);
            PumpUntil(() => !vm.IsLoading);
            Assert.That(vm.Image, Is.Not.Null);
            Assert.That(vm.ShowList, Is.False);

            vm.Step(1).Wait(0);
            PumpUntil(() => !vm.IsLoading);
            Assert.That(vm.Image, Is.Null);
            Assert.That(Rows(vm), Is.EqualTo(new[] { "not a png" }));
            Assert.That(vm.Status, Does.Contain("Cannot decode image"));
            vm.Dispose();
        }

        [AvaloniaTest]
        public void WideImage_IsDecodedAtTheCap()
        {
            var vm = Vm(MakePng("wide.png", ViewerVM.MaxImageSide + 500, 4));
            Load(vm);
            Assert.That(vm.Image.PixelSize.Width, Is.EqualTo(ViewerVM.MaxImageSide));
            vm.Dispose();
        }

        [AvaloniaTest]
        public void LargeFile_ShowsTheHead_AndJumpsToTheTail()
        {
            var line = new string('x', 1023) + "\n";
            var vm = Vm(Make("big.log", "HEAD\n" + string.Concat(Enumerable.Repeat(line, 21 * 1024)) + "TAIL\n"));
            Load(vm);
            Assert.That(vm.Status, Does.Contain("Truncated: first 20 MB"));
            Assert.That(vm.CanToggleEnd, Is.True);
            Assert.That(((ViewerLine)vm.Rows[0]).Text, Is.EqualTo("HEAD"));

            vm.ToggleEnd().Wait(0);
            PumpUntil(() => !vm.IsLoading);
            Assert.That(vm.Status, Does.Contain("Truncated: last 20 MB"));
            Assert.That(((ViewerLine)vm.Rows[vm.Rows.Count - 1]).Text, Is.EqualTo("TAIL"));
            Assert.That(vm.EndText, Is.EqualTo("Start of file"));
        }

        [AvaloniaTest]
        public void EmptyDeletedAndUnreadableFiles_ShowAMessage()
        {
            var vm = Vm(Make("empty", ""), Path.Combine(_dir, "gone"), _dir);
            Load(vm);
            Assert.That(vm.Message, Is.EqualTo("Empty file"));
            vm.Step(1).Wait(0);
            PumpUntil(() => !vm.IsLoading);
            Assert.That(vm.Message, Does.StartWith("Cannot open"));
            vm.Step(1).Wait(0);
            PumpUntil(() => !vm.IsLoading);
            Assert.That(vm.Message, Does.StartWith("Cannot open"));
        }

        [AvaloniaTest]
        public void FastSwitching_DropsStaleResults()
        {
            var vm = Vm(Make("a", new string('a', 1_000_000)), Make("b", "b"));
            var first = vm.Load();
            var second = vm.Step(1);
            PumpUntil(() => first.IsCompleted && second.IsCompleted);
            Assert.That(Rows(vm), Is.EqualTo(new[] { "b" }));
            Assert.That(vm.FilePath, Does.EndWith("b"));
        }

        [AvaloniaTest]
        public void Find_GoesForwardAndBack_AndWraps()
        {
            var vm = Vm(Make("a", "cat\ndog\nCat\n"));
            Load(vm);
            Assert.That(vm.Find("cat", true), Is.True);
            Assert.That(vm.CursorIndex, Is.EqualTo(0));
            vm.Find("cat", true);
            Assert.That(vm.CursorIndex, Is.EqualTo(2));
            vm.Find("cat", true);
            Assert.That(vm.CursorIndex, Is.EqualTo(0));
            vm.Find("cat", false);
            Assert.That(vm.CursorIndex, Is.EqualTo(2));
            Assert.That(vm.Find("cow", true), Is.False);
        }

        [AvaloniaTest]
        public void Window_Keys_SwitchFiles_Find_Hex_Edit_AndClose()
        {
            var vm = Vm(Make("a.txt", "alpha\nbeta"), Make("b.txt", "second"));
            var window = new ViewerWindow(vm);
            window.Show();
            PumpUntil(() => vm.Rows.Count == 2);
            Assert.That(window.CaptureRenderedFrame(), Is.Not.Null);
            var dir = Environment.GetEnvironmentVariable("MMC_SCREENSHOTS");
            if (!string.IsNullOrEmpty(dir))
                window.CaptureRenderedFrame().Save(Path.Combine(dir, "Viewer.png"), PngBitmapEncoderOptions.Default);

            void Press(Key key, RawInputModifiers mods = RawInputModifiers.None)
            {
                window.KeyPress(key, mods, PhysicalKey.None, null);
                window.KeyRelease(key, mods, PhysicalKey.None, null);
                Dispatcher.UIThread.RunJobs();
            }

            Press(Key.F, RawInputModifiers.Control);
            window.KeyTextInput("beta");
            Press(Key.Enter);
            Assert.That(vm.CursorIndex, Is.EqualTo(1));
            Press(Key.Escape);
            Assert.That(window.IsVisible, Is.True, "Esc in the find box only closes the find box");

            Press(Key.Down, RawInputModifiers.Alt);
            PumpUntil(() => vm.FilePath.EndsWith("b.txt") && !vm.IsLoading);
            Press(Key.Up, RawInputModifiers.Alt);
            PumpUntil(() => vm.FilePath.EndsWith("a.txt") && !vm.IsLoading);
            Press(Key.H);
            PumpUntil(() => !vm.IsLoading && ((ViewerLine)vm.Rows[0]).Text.StartsWith("00000000"));
            Press(Key.F4);
            Assert.That(_edited, Is.EqualTo(vm.FilePath));
            window.KeyPress(Key.F3, RawInputModifiers.None, PhysicalKey.None, null);
            PumpUntil(() => !window.IsVisible);
        }

        [AvaloniaTest]
        public void F3_InTheMainWindow_OpensTheViewerForTheCursorFile()
        {
            Make("x.txt", "hello");
            Directory.CreateDirectory(Path.Combine(_dir, "sub"));
            var vm = App.CreateMainVm(new ComplexLogger(new GUILogger()));
            // Never closed: closing MainWindow writes the user's Config.xml.
            var main = new MainWindow { DataContext = vm };
            main.Show();
            vm.Io1.ActualPath = _dir;
            PumpUntil(() => vm.Io1.Files?.Any(f => f.Name == "x.txt") == true);
            vm.Io1.SelectedFile = vm.Io1.Files.First(f => f.Name == "x.txt");
            vm.Io1.ViewCommand.Execute(null);
            PumpUntil(() => main.OwnedWindows.OfType<ViewerWindow>().Any());
            var viewer = main.OwnedWindows.OfType<ViewerWindow>().Single();
            var shown = (ViewerVM)viewer.DataContext;
            PumpUntil(() => shown.Rows.Count == 1);
            Assert.That(shown.FilePath, Is.EqualTo(Path.Combine(_dir, "x.txt")));
            viewer.Close();
        }

        [Test]
        public void F3_IsView_AndOpenMoved()
        {
            var map = new KeyMap(mac: false);
            Assert.That(map["view"].ToString(), Is.EqualTo("F3"));
            Assert.That(map.GesturesOf("open").Select(g => g.ToString()), Is.EqualTo(new[] { "Alt+F3", "E" }));
            // A saved override from 2.2 that still names F3 loads, and F3 runs View.
            var old = new KeyMap(new System.Collections.Generic.Dictionary<string, string> { ["open"] = "F3" }, mac: false);
            var found = old.Find(new Avalonia.Input.KeyEventArgs { Key = Key.F3 });
            Assert.That(found.Id, Is.EqualTo("view"));
        }
    }
}
