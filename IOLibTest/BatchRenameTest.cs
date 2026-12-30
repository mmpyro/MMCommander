using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IOLib;
using NUnit.Framework;

namespace IOLibTest
{
    public class BatchRenameTest
    {
        private string _dir;
        private List<string> _errors;

        [SetUp]
        public void SetUp()
        {
            _dir = Directory.CreateDirectory(Path.Combine(TestPaths.Root, "batch" + Guid.NewGuid().ToString("N"))).FullName;
            _errors = new List<string>();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        private static List<RenameRow> Preview(RenameRule rule, string[] names, string[] existing = null, bool ignoreCase = true)
        {
            var rows = BatchRename.Preview(names.Select(n => new RenameItem(n, false)).ToList(), rule, existing ?? names, ignoreCase, out var error);
            Assert.That(error, Is.Null);
            return rows;
        }

        private void Write(params string[] names)
        {
            foreach (var name in names)
                File.WriteAllText(Path.Combine(_dir, name), name);
        }

        private string Read(string name) => File.ReadAllText(Path.Combine(_dir, name));

        private string[] Entries() => Directory.GetFileSystemEntries(_dir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        private int Execute(params (string, string)[] plan) =>
            BatchRename.Execute(_dir, plan.Select(p => new RenameRow(p.Item1, p.Item2)).ToList(), _errors.Add);

        [Test]
        public void DefaultRule_KeepsEveryName()
        {
            var items = new[] { "a.txt", "Makefile", ".gitignore", ".env.local", "a.", "a..b", "x.tar.gz", "[E].[C]" }
                .Select(n => new RenameItem(n, false)).Append(new RenameItem("folder.v1", true)).ToList();
            var rows = BatchRename.Preview(items, new RenameRule(), items.Select(i => i.Name), true, out _);
            Assert.That(rows.Select(r => r.NewName), Is.EqualTo(items.Select(i => i.Name)));
            Assert.That(rows.Any(r => r.Changed || r.Reason != null), Is.False);
        }

        [Test]
        public void FindReplace_ChangesTheNameButNotTheExtension()
        {
            var rows = Preview(new RenameRule { Find = "T", Replace = "$1", IgnoreCase = true }, new[] { "test.txt" });
            Assert.That(rows[0].NewName, Is.EqualTo("$1es$1.txt"));
        }

        [Test]
        public void Regex_UsesGroups()
        {
            var rows = Preview(new RenameRule { Find = @"(\d+)-(\w+)", Replace = "$2-$1", UseRegex = true }, new[] { "12-ab.jpg" });
            Assert.That(rows[0].NewName, Is.EqualTo("ab-12.jpg"));
        }

        [Test]
        public void Template_CounterWithStartStepDigits()
        {
            var rows = Preview(new RenameRule { Template = "img_[C].[E]", Start = 5, Step = 5, Digits = 3 }, new[] { "a.jpg", "b" });
            Assert.That(rows.Select(r => r.NewName), Is.EqualTo(new[] { "img_005.jpg", "img_010" }));
        }

        [TestCase("(")]
        [TestCase("(a+)+$")]
        public void BadRegex_GivesAnErrorAndNoChange(string pattern)
        {
            var items = new[] { new RenameItem(new string('a', 40) + "!", false) };
            var rows = BatchRename.Preview(items, new RenameRule { Find = pattern, UseRegex = true }, new string[0], true, out var error);
            Assert.That(error, Is.Not.Null);
            Assert.That(rows[0].Changed, Is.False);
        }

        [TestCase("")]
        [TestCase(".")]
        [TestCase("..")]
        [TestCase("a/b")]
        [TestCase("a\\b")]
        [TestCase("a\0b")]
        public void InvalidName_IsMarked(string template)
        {
            Assert.That(Preview(new RenameRule { Template = template }, new[] { "a" })[0].Reason, Is.Not.Null);
        }

        [Test]
        public void DuplicatesAndExistingFiles_AreMarked()
        {
            var same = Preview(new RenameRule { Template = "x" }, new[] { "a", "b" });
            Assert.That(same.All(r => r.Reason != null), Is.True);

            var taken = Preview(new RenameRule { Find = "a", Replace = "B" }, new[] { "a" }, new[] { "a", "b" });
            Assert.That(taken[0].Reason, Is.Not.Null);
            Assert.That(Preview(new RenameRule { Find = "a", Replace = "B" }, new[] { "a" }, new[] { "a", "b" }, false)[0].Reason, Is.Null);
        }

        [Test]
        public void CaseOnlyAndSwappedNames_AreAllowed()
        {
            Assert.That(Preview(new RenameRule { Find = "a", Replace = "A" }, new[] { "a.txt" })[0].Reason, Is.Null);
            var chain = Preview(new RenameRule { Template = "[C]", Start = 2 }, new[] { "1", "2" });
            Assert.That(chain.Select(r => r.Reason), Is.All.Null);
        }

        [Test]
        public void Execute_SwapChainAndCaseOnly()
        {
            Write("a", "b", "c", "d.txt");
            Directory.CreateDirectory(Path.Combine(_dir, "sub"));
            Assert.That(Execute(("a", "b"), ("b", "a"), ("c", "e"), ("d.txt", "D.txt"), ("sub", "Sub")), Is.EqualTo(5));
            Assert.That(_errors, Is.Empty);
            Assert.That(Entries(), Is.EqualTo(new[] { "D.txt", "Sub", "a", "b", "e" }));
            Assert.That(new[] { Read("a"), Read("b"), Read("e") }, Is.EqualTo(new[] { "b", "a", "c" }));
        }

        [Test]
        public void Execute_NeverOverwrites_AndRestoresEverything()
        {
            Write("a", "b", "taken");
            Assert.That(Execute(("a", "c"), ("b", "taken")), Is.EqualTo(0));
            Assert.That(Entries(), Is.EqualTo(new[] { "a", "b", "taken" }));
            Assert.That(Read("taken"), Is.EqualTo("taken"));
            Assert.That(_errors, Is.Not.Empty);
        }

        [Test]
        public void Execute_MissingSource_RestoresTheRest()
        {
            Write("a");
            Assert.That(Execute(("a", "b"), ("gone", "c")), Is.EqualTo(0));
            Assert.That(Entries(), Is.EqualTo(new[] { "a" }));
            Assert.That(_errors, Is.Not.Empty);
        }

        [Test]
        public void Execute_RefusesANameThatLeavesTheFolder()
        {
            Write("a");
            Assert.That(Execute(("a", "../a")), Is.EqualTo(0));
            Assert.That(Entries(), Is.EqualTo(new[] { "a" }));
        }

        [Test]
        public void Execute_RenamesALinkNotItsTarget()
        {
            if (OperatingSystem.IsWindows())
                Assert.Ignore("Creating links needs rights on Windows.");
            var target = Directory.CreateDirectory(Path.Combine(_dir, "target")).FullName;
            Directory.CreateSymbolicLink(Path.Combine(_dir, "link"), target);
            Write("f");
            File.CreateSymbolicLink(Path.Combine(_dir, "flink"), "f");
            File.CreateSymbolicLink(Path.Combine(_dir, "broken"), "nowhere");
            Assert.That(Execute(("link", "link2"), ("flink", "flink2"), ("broken", "broken2")), Is.EqualTo(3), string.Join("; ", _errors));
            Assert.That(Entries(), Is.EqualTo(new[] { "broken2", "f", "flink2", "link2", "target" }));
            Assert.That(new FileInfo(Path.Combine(_dir, "link2")).LinkTarget, Is.EqualTo(target));
            Assert.That(new FileInfo(Path.Combine(_dir, "flink2")).LinkTarget, Is.EqualTo("f"));
        }
    }
}
