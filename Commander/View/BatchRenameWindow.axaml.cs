using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using IOLib;

namespace Commander.View
{
    // ShowDialog<IReadOnlyList<RenameRow>>: the rows to rename, or null when cancelled.
    public partial class BatchRenameWindow : DialogWindow
    {
        private readonly IReadOnlyList<RenameItem> _items;
        private readonly IReadOnlyCollection<string> _existing;
        private List<RenameRow> _rows;

        public BatchRenameWindow(IReadOnlyList<RenameItem> items, IReadOnlyCollection<string> existing)
        {
            _items = items;
            _existing = existing;
            InitializeComponent();
            TitleText.Text = string.Format("Batch rename: {0} item(s)", items.Count);
            var rule = new RenameRule();
            TemplateBox.Text = rule.Template;
            StartBox.Text = rule.Start.ToString();
            StepBox.Text = rule.Step.ToString();
            DigitsBox.Text = rule.Digits.ToString();
            foreach (var box in new[] { FindBox, ReplaceBox, TemplateBox, StartBox, StepBox, DigitsBox })
                box.TextChanged += (_, _) => UpdatePreview();
            RegexBox.IsCheckedChanged += (_, _) => UpdatePreview();
            IgnoreCaseBox.IsCheckedChanged += (_, _) => UpdatePreview();
            Opened += (_, _) => FindBox.Focus();
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            var numbersOk = int.TryParse(StartBox.Text, out var start) & int.TryParse(StepBox.Text, out var step)
                & int.TryParse(DigitsBox.Text, out var digits);
            var rule = new RenameRule
            {
                Find = FindBox.Text,
                Replace = ReplaceBox.Text,
                UseRegex = RegexBox.IsChecked == true,
                IgnoreCase = IgnoreCaseBox.IsChecked == true,
                Template = TemplateBox.Text,
                Start = start,
                Step = step,
                Digits = digits,
            };
            // macOS and Windows disks ignore case by default.
            _rows = BatchRename.Preview(_items, rule, _existing, !OperatingSystem.IsLinux(), out var error);
            if (!numbersOk)
                error ??= "Counter values must be whole numbers.";
            PreviewList.ItemsSource = _rows;

            var changed = _rows.Count(r => r.Changed);
            var problems = _rows.Count(r => r.Reason != null);
            StatusText.Text = error ?? (problems > 0 ? problems + " item(s) cannot be renamed." : changed + " item(s) will be renamed.");
            StatusText.Classes.Set("error", error != null || problems > 0);
            RenameButton.IsEnabled = error == null && problems == 0 && changed > 0;
        }

        private void CancelButton_OnClick(object sender, RoutedEventArgs e) => Close(null);

        private void RenameButton_OnClick(object sender, RoutedEventArgs e) =>
            Close((IReadOnlyList<RenameRow>)_rows.Where(r => r.Changed).ToList());
    }
}
