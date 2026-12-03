using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace JVTWpf
{
    internal sealed class WatchRulesWindow : Window
    {
        private readonly WatchController controller;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        internal readonly DataGrid RuleRows, LogRows;
        internal readonly TextBox Source, Pattern, Destination;
        internal readonly ComboBox ActionPicker, Preset;
        internal readonly CheckBox EnabledRule;
        internal readonly Button PreviewButton, SaveButton;
        private readonly Button start, pause, stop, retry;
        private readonly TextBlock status;
        private string tested;
        private bool previewing, closed, refresh;
        private Guid selected;

        internal WatchRulesWindow(WatchController controller)
        {
            this.controller = controller;
            Width = 1040; Height = 670; MinWidth = 720; MinHeight = 550;
            Title = UiText.Get("Recording folder automation");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "UiCanvas");

            var root = new Grid { Margin = new Thickness(18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridLengthUnitType.Star), MinHeight = 85 });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.4, GridLengthUnitType.Star), MinHeight = 110 });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = root;

            var header = new StackPanel();
            root.Children.Add(header);
            header.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            header.Children.Add(Label("Only finished recordings in folders you choose can trigger a rule."));
            var global = new WrapPanel { Margin = new Thickness(0, 7, 0, 5) };
            header.Children.Add(global);
            start = Add(global, "Start watching", Start, true);
            pause = Add(global, "Pause watching", () => controller.Stop(false));
            stop = Add(global, "Stop and cancel automatic exports", () => controller.Stop(true));
            Add(global, "New watch rule", ResetCase);
            Add(global, "Remove rule", Remove);

            RuleRows = Table();
            RuleRows.Columns.Add(Column("Input folder", "FolderLabel", new DataGridLength(1, DataGridLengthUnitType.Star)));
            RuleRows.Columns.Add(Column("Filename pattern", "Pattern", new DataGridLength(140)));
            RuleRows.Columns.Add(Column("Action", "ActionLabel", new DataGridLength(175)));
            RuleRows.Columns.Add(Column("Preset", "PresetLabel", new DataGridLength(135)));
            RuleRows.Columns.Add(Column("Status", "StateLabel", new DataGridLength(115)));
            Grid.SetRow(RuleRows, 1);
            root.Children.Add(RuleRows);

            var editor = new StackPanel { Margin = new Thickness(0, 10, 0, 7) };
            Grid.SetRow(editor, 2);
            root.Children.Add(editor);
            var locations = new WrapPanel();
            editor.Children.Add(locations);
            Source = DirectoryField(locations, "Input folder");
            Destination = DirectoryField(locations, "Output folder");
            var rules = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            editor.Children.Add(rules);
            Pattern = new TextBox { Width = 120, MaxLength = 80, Margin = new Thickness(0, 0, 8, 3) };
            Field(rules, "Filename pattern", Pattern);
            ActionPicker = new ComboBox { Width = 170, Margin = new Thickness(0, 0, 8, 3),
                ItemsSource = new[] { WatchRule.Queue, WatchRule.Remux, WatchRule.Convert }.Select(UiText.Get).ToArray() };
            Field(rules, "Action", ActionPicker);
            Preset = new ComboBox { Width = 144, Margin = new Thickness(0, 0, 8, 3),
                ItemsSource = ExportPresets.Defaults().Items.Select(row => new { row.Name, Label = UiText.Get(row.Name) }).ToArray(),
                DisplayMemberPath = "Label", SelectedValuePath = "Name" };
            Field(rules, "Preset", Preset);
            EnabledRule = new CheckBox { Content = UiText.Get("Enable this rule"), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 8, 7) };
            rules.Children.Add(EnabledRule);
            PreviewButton = Add(rules, "Dry-run preview", DryRun);
            SaveButton = Add(rules, "Save rule", Save, true);

            var logs = new DockPanel();
            Grid.SetRow(logs, 3);
            root.Children.Add(logs);
            var logActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(logActions, Dock.Top);
            logs.Children.Add(logActions);
            Add(logActions, "Show watch log", Draw);
            retry = Add(logActions, "Retry selected recording", Retry);
            LogRows = Table();
            LogRows.Columns.Add(Column("Recording", "Name", new DataGridLength(1, DataGridLengthUnitType.Star)));
            LogRows.Columns.Add(Column("Status", "StateLabel", new DataGridLength(115)));
            LogRows.Columns.Add(Column("Date", "TimeLabel", new DataGridLength(138)));
            LogRows.Columns.Add(Column("Expected or actual output", "Output", new DataGridLength(2, DataGridLengthUnitType.Star)));
            logs.Children.Add(LogRows);
            status = Label("");
            status.Margin = new Thickness(0, 7, 0, 0);
            Grid.SetRow(status, 4);
            root.Children.Add(status);

            RuleRows.SelectionChanged += (s, e) =>
            { if (!refresh && RuleRows.SelectedItem is WatchRule row) Fill(row); };
            LogRows.SelectionChanged += (s, e) => RetryState();
            ActionPicker.SelectionChanged += (s, e) => UpdateFields();
            controller.Changed += OnChange;
            Closed += (s, e) => { closed = true; lifetime.Cancel(); lifetime.Dispose(); controller.Changed -= OnChange; };
            ResetCase();
            Draw();
        }

        private void OnChange(object sender, EventArgs args) { if (!closed && !previewing) Draw(); }

        private void Draw()
        {
            refresh = true;
            RuleRows.ItemsSource = controller.Rules.Rules.ToArray();
            RuleRows.SelectedItem = controller.Rules.Rules.FirstOrDefault(row => row.Id == selected);
            LogRows.ItemsSource = controller.Rules.Entries.OrderByDescending(row => row.TimeUtc).Take(120).ToArray();
            refresh = false;
            status.Text = controller.Warning ?? UiText.Get(controller.Rules.Running ? "Watching enabled rules." :
                "Automation is paused. Existing files are never overwritten.");
            start.IsEnabled = controller.CanEdit && !controller.Rules.Running;
            pause.IsEnabled = controller.CanEdit && controller.Rules.Running;
            stop.IsEnabled = controller.CanEdit;
            SaveButton.IsEnabled = controller.CanEdit;
            UpdateFields();
            RetryState();
        }

        private void UpdateFields()
        {
            Destination.IsEnabled = ActionPicker.SelectedIndex > 0;
            Preset.IsEnabled = ActionPicker.SelectedIndex == 2;
        }

        private void RetryState()
        {
            if (retry != null && LogRows != null)
                retry.IsEnabled = controller.CanEdit && WatchController.CanRetry(LogRows.SelectedItem as WatchEntry);
        }

        private async void Retry()
        {
            var entry = LogRows.SelectedItem as WatchEntry;
            if (entry != null) await controller.Retry(entry.Id);
        }

        private void ResetCase()
        {
            selected = Guid.NewGuid();
            tested = null;
            refresh = true;
            RuleRows.SelectedIndex = -1;
            refresh = false;
            Source.Text = Destination.Text = "";
            Pattern.Text = "*.mp4";
            ActionPicker.SelectedIndex = 0;
            Preset.SelectedValue = "High quality";
            EnabledRule.IsChecked = false;
        }

        private void Fill(WatchRule rule)
        {
            selected = rule.Id; tested = null;
            Source.Text = rule.Source; Destination.Text = rule.Destination ?? "";
            Pattern.Text = rule.Pattern;
            ActionPicker.SelectedIndex = rule.Action == WatchRule.Queue ? 0 : rule.Action == WatchRule.Remux ? 1 : 2;
            Preset.SelectedValue = rule.Preset ?? "High quality";
            EnabledRule.IsChecked = rule.Enabled;
        }

        private WatchRule Draft()
        {
            return new WatchRule
            {
                Id = selected, Source = Source.Text.Trim(), Pattern = Pattern.Text.Trim(),
                Destination = ActionPicker.SelectedIndex == 0 ? null : Destination.Text.Trim(),
                Action = ActionPicker.SelectedIndex == 0 ? WatchRule.Queue : ActionPicker.SelectedIndex == 1 ? WatchRule.Remux : WatchRule.Convert,
                Preset = Preset.SelectedValue as string, Enabled = EnabledRule.IsChecked == true
            };
        }

        private static string Fingerprint(WatchRule rule)
        {
            return string.Join("|", rule.Id, rule.Source, rule.Pattern, rule.Destination, rule.Action, rule.Preset);
        }

        private WatchRules Replace(WatchRule rule)
        {
            var draft = controller.Rules.Copy();
            int index = draft.Rules.FindIndex(row => row.Id == selected);
            if (index >= 0) draft.Rules[index] = rule; else draft.Rules.Add(rule);
            return draft;
        }

        private async void DryRun()
        {
            if (previewing || closed) return;
            var rule = Draft();
            previewing = true;
            PreviewButton.IsEnabled = false;
            status.Text = UiText.Get("Checking finished recordings without queueing anything…");
            try
            {
                var preview = await controller.Preview(Replace(rule), rule, lifetime.Token);
                if (closed) return;
                LogRows.ItemsSource = preview;
                tested = Fingerprint(rule);
                status.Text = UiText.Format("Dry run: {0} finished matches. No files were queued or written.", preview.Count);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (WatchController.CanReport(ex) || ex is ArgumentException)
            { if (!closed) status.Text = ex.Message; }
            finally
            {
                previewing = false;
                if (!closed) PreviewButton.IsEnabled = true;
            }
        }

        private void Save()
        {
            var draft = Draft();
            var existing = controller.Rules.Rules.FirstOrDefault(row => row.Id == draft.Id);
            if (draft.Enabled && !(existing?.Enabled == true && Fingerprint(existing) == Fingerprint(draft)) &&
                tested != Fingerprint(draft))
            {
                status.Text = UiText.Get("Run a dry-run preview of this configuration before enabling it.");
                return;
            }
            TryApply(Replace(draft));
        }

        private void TryApply(WatchRules rules)
        {
            try
            {
                if (!controller.Apply(rules)) status.Text = controller.Warning ?? UiText.Get("Watch rules could not be saved.");
            }
            catch (Exception ex) when (WatchController.CanReport(ex)) { status.Text = ex.Message; }
        }

        private void Start()
        {
            var next = controller.Rules.Copy();
            if (!next.Rules.Any(row => row.Enabled)) { status.Text = UiText.Get("Save and enable at least one rule first."); return; }
            next.Running = true;
            TryApply(next);
        }

        private void Remove()
        {
            var next = controller.Rules.Copy();
            if (next.Rules.RemoveAll(row => row.Id == selected) == 0) return;
            if (!next.Rules.Any(row => row.Enabled)) next.Running = false;
            TryApply(next);
            ResetCase();
        }

        private TextBox DirectoryField(Panel parent, string label)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var box = new TextBox { Width = 257, MaxLength = 1024, Margin = new Thickness(0, 0, 4, 3) };
            System.Windows.Automation.AutomationProperties.SetName(box, UiText.Get(label));
            row.Children.Add(box);
            Add(row, "Browse folder…", () =>
            {
                using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = UiText.Get(label) })
                    if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) box.Text = dialog.SelectedPath;
            });
            var slot = new StackPanel();
            slot.Children.Add(Label(label));
            slot.Children.Add(row);
            parent.Children.Add(slot);
            return box;
        }

        private static DataGrid Table()
        {
            return new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single };
        }

        private static DataGridTextColumn Column(string label, string binding, DataGridLength width)
        { return new DataGridTextColumn { Header = UiText.Get(label), Binding = new Binding(binding), Width = width }; }

        private static TextBlock Label(string text)
        {
            var block = new TextBlock { Text = UiText.Get(text), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) };
            block.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            return block;
        }

        private static void Field(Panel parent, string name, Control item)
        {
            var column = new StackPanel();
            column.Children.Add(Label(name));
            System.Windows.Automation.AutomationProperties.SetName(item, UiText.Get(name));
            column.Children.Add(item);
            parent.Children.Add(column);
        }

        private static Button Add(Panel parent, string text, Action action, bool primary = false)
        {
            var button = new Button { Content = UiText.Get(text), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 7, 4) };
            if (primary) button.SetResourceReference(StyleProperty, "UiPrimaryButton");
            button.Click += (s, e) => action();
            parent.Children.Add(button);
            return button;
        }
    }

    public partial class MainWindow
    {
        private WatchController watchedFolders;
        private WatchRulesWindow watchRulesWindow;

        private void LoadWatchRules(object sender, RoutedEventArgs args)
        {
            if (Application.Current is App) EnsureWatchController();
        }

        private void EnsureWatchController()
        {
            if (watchedFolders != null) return;
            watchedFolders = new WatchController(WatchRules.DefaultPath, ExportPresets.DefaultPath, Dispatcher,
                (path, details) =>
                {
                    if (closing || exitingAfterExports || videoClips.Count >= 100) return false;
                    videoClips.Add(RecentRecordings.BuildClip(path, details, videoClips.Select(row => row.OutputName)));
                    recordingStatus.Text = UiText.Format("Queued {0}", Path.GetFileName(path));
                    return true;
                }, () => !closing && !exitingAfterExports);
            Closed += (s, e) => watchedFolders.Dispose();
        }

        private void OpenWatchRules(object sender, RoutedEventArgs args)
        {
            EnsureWatchController();
            if (watchRulesWindow != null) { watchRulesWindow.Activate(); return; }
            watchRulesWindow = new WatchRulesWindow(watchedFolders) { Owner = this };
            watchRulesWindow.Closed += (s, e) => watchRulesWindow = null;
            watchRulesWindow.Show();
        }
    }
}
