using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace IOLib
{
    public record RenameItem(string Name, bool IsDirectory);

    public class RenameRule
    {
        public string Find { get; set; } = "";
        public string Replace { get; set; } = "";
        public bool UseRegex { get; set; }
        public bool IgnoreCase { get; set; }
        // [N] name, [E] extension, [C] counter. A "." before an empty [E] is left out, so this keeps every name.
        public string Template { get; set; } = "[N].[E]";
        public int Start { get; set; } = 1;
        public int Step { get; set; } = 1;
        public int Digits { get; set; } = 1;
    }

    public class RenameRow
    {
        public RenameRow(string name, string newName)
        {
            Name = name;
            NewName = newName;
        }

        public string Name { get; }
        public string NewName { get; }
        public bool Changed => Name != NewName;
        // Why this row cannot be renamed; null when it can.
        public string Reason { get; set; }
    }

    public static class BatchRename
    {
        private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);
        // The preview runs on every keystroke, so many slow-but-not-timed-out matches must not freeze the dialog.
        private static readonly TimeSpan PreviewBudget = TimeSpan.FromSeconds(2);

        /// <param name="existing">Every entry of the folder, including the items themselves.</param>
        /// <param name="error">Set when the regular expression cannot be used; the rows then keep their names.</param>
        public static List<RenameRow> Preview(IReadOnlyList<RenameItem> items, RenameRule rule, IEnumerable<string> existing,
            bool ignoreCase, out string error)
        {
            List<RenameRow> rows;
            error = null;
            try
            {
                rows = NewNames(items, rule);
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                error = ex is RegexMatchTimeoutException ? "The regular expression takes too long." : "Invalid regular expression: " + ex.Message;
                return items.Select(i => new RenameRow(i.Name, i.Name)).ToList();
            }

            var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var leaving = rows.Where(r => r.Changed).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
            var staying = existing.Where(n => !leaving.Contains(n)).ToHashSet(comparer);
            var count = rows.GroupBy(r => r.NewName, comparer).ToDictionary(g => g.Key, g => g.Count(), comparer);
            foreach (var row in rows)
            {
                // Unchanged rows never carry a reason of their own, except as one side of a duplicate.
                if (count[row.NewName] > 1)
                    row.Reason = "Same name as another item";
                else if (row.Changed)
                    row.Reason = Invalid(row.NewName) ?? (staying.Contains(row.NewName) ? "Already exists" : null);
            }
            return rows;
        }

        private static List<RenameRow> NewNames(IReadOnlyList<RenameItem> items, RenameRule rule)
        {
            var find = rule.Find ?? "";
            var replace = rule.Replace ?? "";
            Regex regex = null;
            if (rule.UseRegex && find.Length > 0)
                regex = new Regex(find, rule.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None, MatchTimeout);
            var clock = Stopwatch.StartNew();
            var rows = new List<RenameRow>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                var name = items[i].Name;
                // A leading dot (".env") or a trailing one ("a.") does not start an extension.
                var dot = items[i].IsDirectory ? -1 : name.LastIndexOf('.');
                var hasExt = dot > 0 && dot < name.Length - 1;
                var stem = hasExt ? name.Substring(0, dot) : name;
                var ext = hasExt ? name.Substring(dot + 1) : "";
                if (regex != null)
                    stem = regex.Replace(stem, replace);
                else if (find.Length > 0)
                    stem = stem.Replace(find, replace, rule.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                if (clock.Elapsed > PreviewBudget)
                    throw new RegexMatchTimeoutException();
                var counter = (rule.Start + (long)i * rule.Step).ToString("D" + Math.Clamp(rule.Digits, 1, 10));
                // One pass, so a "[E]" inside a file name is not expanded again.
                var newName = Regex.Replace(rule.Template ?? "", @"\.\[E\]|\[N\]|\[E\]|\[C\]", m => m.Value switch
                {
                    "[N]" => stem,
                    "[E]" => ext,
                    "[C]" => counter,
                    _ => ext.Length == 0 ? "" : "." + ext,
                });
                rows.Add(new RenameRow(name, newName));
            }
            return rows;
        }

        private static string Invalid(string name)
        {
            if (name.Length == 0)
                return "Empty name";
            if (name == "." || name == "..")
                return "Reserved name";
            if (name.IndexOfAny(new[] { '/', '\\' }) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "Invalid character";
            // Windows drops these silently, which could land on another file.
            if (OperatingSystem.IsWindows() && (name.EndsWith('.') || name.EndsWith(' ')))
                return "Ends with a dot or space";
            return null;
        }

        private class Step
        {
            public string Old, New, Temp, Current;
        }

        // Renames everything through temporary names, so swaps, chains and case-only renames work. All or nothing:
        // after a failure every file that can be is put back. Returns the number of items left under their new name.
        public static int Execute(string folder, IReadOnlyList<RenameRow> plan, Action<string> logError)
        {
            var steps = plan.Where(r => r.Changed).Select(r => new Step
            {
                Old = r.Name,
                New = r.NewName,
                // shortcut: a killed app leaves this name behind, so it says which file it was (when that fits).
                Temp = "~mmc-" + Guid.NewGuid().ToString("N").Substring(0, 12) + (r.Name.Length <= 60 ? "-" + r.Name : ""),
                Current = r.Name,
            }).ToList();

            foreach (var step in steps)
            {
                var invalid = Invalid(step.New);
                if (invalid != null)
                {
                    logError(string.Format("Cannot rename {0} to {1}: {2}", step.Old, step.New, invalid));
                    return 0;
                }
            }

            var ok = steps.All(s => Move(folder, s, s.Temp, s.New, logError)) && steps.All(s => Move(folder, s, s.New, s.New, logError));
            if (ok)
                return steps.Count;

            // Free all the new names first: one of them can be another item's old name.
            foreach (var step in steps.Where(s => s.Current == s.New))
                Move(folder, step, step.Temp, step.Old, logError);
            foreach (var step in steps.Where(s => s.Current != s.Old))
                Move(folder, step, step.Old, step.Old, logError);
            foreach (var step in steps.Where(s => s.Current != s.Old))
                logError(string.Format("{0} could not be restored. It is now {1}", step.Old, Path.Combine(folder, step.Current)));
            return steps.Count(s => s.Current == s.New);
        }

        // Moves one item inside the folder. Never overwrites. "wanted" is only for the message.
        private static bool Move(string folder, Step step, string target, string wanted, Action<string> logError)
        {
            var from = Path.Combine(folder, step.Current);
            var to = Path.Combine(folder, target);
            try
            {
                if (File.Exists(to) || Directory.Exists(to) || new FileInfo(to).LinkTarget != null)
                    throw new IOException(target + " already exists.");
                var link = OperatingSystem.IsWindows() ? null : new FileInfo(from).LinkTarget;
                if (link != null && Directory.Exists(from))
                {
                    // .NET cannot rename a link to a folder on Unix (Directory.Move follows it), so make it again.
                    Directory.CreateSymbolicLink(to, link);
                    try
                    {
                        File.Delete(from);
                    }
                    catch
                    {
                        File.Delete(to);
                        throw;
                    }
                }
                else if (Directory.Exists(from))
                    Directory.Move(from, to);
                else
                    File.Move(from, to);
                step.Current = target;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                logError(string.Format("Cannot rename {0} to {1}: {2}", step.Old, wanted, ex.Message));
                return false;
            }
        }
    }
}
