using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace JVTWpf
{
    internal sealed class ExportHistoryWindow : Window
    {
        private readonly ExportHistory history;
        internal FrameworkElement TakeContentForDock()
        {
            var view = (FrameworkElement)Content;
            Content = null;
            return view;
        }
        internal readonly DataGrid Rows;
        internal readonly TextBox Search;
        internal readonly ComboBox StateFilter;
        internal readonly ComboBox DateFilter;
        internal readonly Button CopyFile;
        internal readonly Button CopyPath;
        private readonly Button open;
        private readonly Button folder;
        private readonly Button forget;
        private readonly TextBox outputPath;
        private readonly TextBlock status;
        private ICollectionView view;

        internal ExportHistoryWindow(ExportHistory history)
        {
            this.history = history;
            Title = UiText.Get("Export history");
            Width = 990;
            Height = 535;
            MinWidth = 640;
            MinHeight = 425;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "UiCanvas");

            var body = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
            Content = body;
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            header.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            var hint = Muted("Find completed exports and previous export jobs.");
            hint.Margin = new Thickness(0, 4, 0, 11);
            header.Children.Add(hint);
            var filters = new WrapPanel();
            header.Children.Add(filters);
            Search = new TextBox { MinWidth = 220, Margin = new Thickness(0, 2, 10, 4) };
            AddFilter(filters, "Search exports", Search);
            StateFilter = Picker("All statuses", "Completed", "Failed", "Cancelled", "Partial", "Missing");
            AddFilter(filters, "Status", StateFilter);
            DateFilter = Picker("Any date", "Last 7 days", "Last 30 days", "Last 90 days");
            AddFilter(filters, "Date range", DateFilter);
            DockPanel.SetDock(header, Dock.Top);
            body.Children.Add(header);

            var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            body.Children.Add(footer);
            outputPath = new TextBox { IsReadOnly = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 8) };
            System.Windows.Automation.AutomationProperties.SetName(outputPath, UiText.Get("Selected output path"));
            footer.Children.Add(outputPath);
            var actions = new WrapPanel();
            footer.Children.Add(actions);
            open = Button(actions, "Open file", OpenFile, true);
            CopyFile = Button(actions, "Copy file", CopySelectedFiles);
            CopyPath = Button(actions, "Copy output path", CopySelectedPath);
            folder = Button(actions, "Open output folder", OpenFolder);
            forget = Button(actions, "Forget selected", ForgetSelected);
            Button(actions, "Forget entries older than 30 days", ForgetOld);
            Button(actions, "Refresh history", Reload);
            status = Muted("Forgetting history does not delete media files.");
            status.Margin = new Thickness(0, 3, 0, 0);
            status.MinHeight = 21;
            footer.Children.Add(status);

            Rows = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Extended,
                SelectionUnit = DataGridSelectionUnit.FullRow
            };
            Rows.Columns.Add(Column("Output", "Name", "Name", new DataGridLength(1, DataGridLengthUnitType.Star), 130));
            Rows.Columns.Add(Column("Date", "DateLabel", "CreatedUtc", new DataGridLength(133)));
            Rows.Columns.Add(Column("Size", "SizeLabel", "Bytes", new DataGridLength(148)));
            Rows.Columns.Add(Column("Format", "Format", "Format", new DataGridLength(60)));
            Rows.Columns.Add(Column("Source summary", "SourceSummary", "SourceCount", new DataGridLength(115)));
            Rows.Columns.Add(Column("Job status", "StatusLabel", "State", new DataGridLength(125)));
            Rows.Columns.Add(Column("File status", "Availability", "Missing", new DataGridLength(88)));
            body.Children.Add(Rows);
            Rows.SelectionChanged += (sender, args) => UpdateSelection();
            Rows.MouseDoubleClick += (sender, args) =>
            {
                if (ItemsControl.ContainerFromElement(Rows, args.OriginalSource as DependencyObject) is DataGridRow) OpenFile();
            };
            Rows.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.Enter && open.IsEnabled) { OpenFile(); args.Handled = true; }
                else if (args.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && CopyFile.IsEnabled)
                { CopySelectedFiles(); args.Handled = true; }
            };
            Search.TextChanged += (sender, args) => Filter();
            StateFilter.SelectionChanged += (sender, args) => Filter();
            DateFilter.SelectionChanged += (sender, args) => Filter();
            history.Changed += OnHistoryChanged;
            Closed += (sender, args) => history.Changed -= OnHistoryChanged;
            Activated += (sender, args) => Reload();
            Reload();
        }

        private void OnHistoryChanged(object sender, EventArgs args) { Reload(); }

        private void Reload()
        {
            var selected = Selected().Select(row => row.Id).ToArray();
            var sort = view == null || view.SortDescriptions.Count == 0
                ? new[] { new SortDescription("CreatedUtc", ListSortDirection.Descending) }
                : view.SortDescriptions.ToArray();
            var entries = history.Read();
            Rows.ItemsSource = entries;
            view = CollectionViewSource.GetDefaultView(entries);
            using (view.DeferRefresh())
            {
                view.Filter = Matches;
                foreach (var direction in sort) view.SortDescriptions.Add(direction);
            }
            foreach (var row in entries.Where(item => selected.Contains(item.Id) && Matches(item)))
                Rows.SelectedItems.Add(row);
            UpdateSelection();
            status.Text = history.LastWarning ?? (entries.Length == 0
                ? UiText.Get("No exports have been recorded yet.")
                : UiText.Get("Forgetting history does not delete media files."));
        }

        private void Filter()
        {
            if (view == null) return;
            view.Refresh();
            UpdateSelection();
            status.Text = view.IsEmpty ? UiText.Get("No exports match these filters.")
                : UiText.Get("Forgetting history does not delete media files.");
        }

        private bool Matches(object item)
        {
            var row = (ExportHistoryEntry)item;
            int range = DateFilter.SelectedIndex;
            if (range > 0 && row.CreatedUtc < DateTime.UtcNow.AddDays(range == 1 ? -7 : range == 2 ? -30 : -90)) return false;
            switch (StateFilter.SelectedIndex)
            {
                case 1: if (row.State != "Completed") return false; break;
                case 2: if (row.State != "Failed") return false; break;
                case 3: if (row.State != "Cancelled") return false; break;
                case 4: if (!row.IsPartial) return false; break;
                case 5: if (!row.Missing) return false; break;
            }
            var query = Search.Text.Trim();
            return query.Length == 0 || new[] { row.Name, row.Path, row.StatusLabel, row.Format }
                .Any(value => value != null && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private ExportHistoryEntry[] Selected() { return Rows.SelectedItems.OfType<ExportHistoryEntry>().ToArray(); }

        private void UpdateSelection()
        {
            var row = Rows.SelectedItem as ExportHistoryEntry;
            var entries = Selected();
            outputPath.Text = row?.Path ?? "";
            CopyPath.IsEnabled = open.IsEnabled = folder.IsEnabled = row?.HasOutput == true;
            CopyFile.IsEnabled = entries.Length != 0 && entries.All(item => item.HasOutput);
            forget.IsEnabled = entries.Length != 0;
        }

        private void CopySelectedFiles()
        {
            var paths = new List<string>();
            foreach (var row in Selected())
            {
                if (!Ready(row)) return;
                paths.Add(row.Path);
            }
            if (paths.Count == 0) return;
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            data.SetData("Preferred DropEffect", new MemoryStream(new byte[] { 1, 0, 0, 0 }, false));
            try { Clipboard.SetDataObject(data, true); status.Text = UiText.Get("Selected files copied."); }
            catch (ExternalException) { status.Text = UiText.Get("Clipboard is busy. Try again."); }
        }

        private void CopySelectedPath()
        {
            var row = Rows.SelectedItem as ExportHistoryEntry;
            if (row?.HasOutput != true) return;
            try { Clipboard.SetDataObject(row.Path, true); status.Text = UiText.Get("Path copied."); }
            catch (ExternalException) { status.Text = UiText.Get("Clipboard is busy. Try again."); }
        }

        private bool Ready(ExportHistoryEntry row)
        {
            if (!row.HasOutput) return false;
            try
            {
                // Refuse replacements whose size differs, or paths with an active
                // writer. No video's contents need to be read into memory.
                using (var file = new FileStream(row.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    if (file.Length == row.Bytes) return true;
                status.Text = UiText.Format("Output has changed since export: {0}", row.Name);
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            { status.Text = UiText.Format("Output no longer exists: {0}", row.Name); Rows.Items.Refresh(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { status.Text = UiText.Format("Output is busy or unavailable: {0}", row.Name); }
            return false;
        }

        private void OpenFile()
        {
            var row = Rows.SelectedItem as ExportHistoryEntry;
            if (row != null && Ready(row)) OpenShell(row.Path);
        }

        private void OpenFolder()
        {
            var row = Rows.SelectedItem as ExportHistoryEntry;
            if (row?.HasOutput != true) return;
            var parent = Path.GetDirectoryName(row.Path);
            if (Directory.Exists(parent)) OpenShell(parent);
            else status.Text = UiText.Get("The output folder is missing.");
        }

        private void OpenShell(string path)
        {
            try { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            { status.Text = UiText.Get("Windows could not open this location or file."); }
        }

        private void ForgetSelected()
        {
            var entries = Selected();
            if (entries.Length == 0 || !Confirm("Forget the selected history entries? Media files will not be deleted.")) return;
            if (!history.Remove(entries.Select(row => row.Id))) status.Text = history.LastWarning;
        }

        private void ForgetOld()
        {
            if (!Confirm("Forget all history entries older than 30 days? Media files will not be deleted.")) return;
            if (!history.RemoveBefore(DateTime.UtcNow.AddDays(-30))) status.Text = history.LastWarning;
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this, UiText.Get(message), Title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private static TextBlock Muted(string text)
        {
            var block = new TextBlock { Text = UiText.Get(text), TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            return block;
        }

        private static ComboBox Picker(params string[] labels)
        {
            var box = new ComboBox { ItemsSource = labels.Select(UiText.Get).ToArray(), SelectedIndex = 0,
                Width = 144, Margin = new Thickness(0, 2, 10, 4) };
            return box;
        }

        private static void AddFilter(Panel panel, string label, Control control)
        {
            System.Windows.Automation.AutomationProperties.SetName(control, UiText.Get(label));
            var slot = new StackPanel();
            slot.Children.Add(Muted(label));
            slot.Children.Add(control);
            panel.Children.Add(slot);
        }

        private static Button Button(Panel panel, string label, Action click, bool primary = false)
        {
            var button = new Button { Content = UiText.Get(label), Margin = new Thickness(0, 0, 7, 5) };
            if (primary) button.SetResourceReference(StyleProperty, "UiPrimaryButton");
            button.Click += (sender, args) => click();
            panel.Children.Add(button);
            return button;
        }

        private static DataGridTextColumn Column(string label, string binding, string sort, DataGridLength width, double minimum = 0)
        {
            return new DataGridTextColumn { Header = UiText.Get(label), Binding = new Binding(binding) { Mode = BindingMode.OneWay },
                SortMemberPath = sort, Width = width, MinWidth = minimum };
        }
    }

    public partial class MainWindow
    {
        private ExportHistoryWindow exportHistoryWindow;

        private void OpenExportHistory(object sender, RoutedEventArgs args)
        {
            if (TryShowAdvancedDestination(WorkspaceDestination.Exports)) return;
            if (exportHistoryWindow != null) { exportHistoryWindow.Activate(); return; }
            exportHistoryWindow = new ExportHistoryWindow(ExportHistory.Shared) { Owner = this };
            exportHistoryWindow.Closed += (s, e) => exportHistoryWindow = null;
            exportHistoryWindow.Show();
        }
    }
}
