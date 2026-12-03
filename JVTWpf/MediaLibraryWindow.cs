using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace JVTWpf
{
    internal sealed class MediaLibraryWindow : Window
    {
        private readonly string config;
        private Window dockedOwner;
        private Window DialogHost { get { return dockedOwner ?? this; } }
        internal FrameworkElement TakeContentForDock(Window owner)
        {
            dockedOwner = owner;
            var view = (FrameworkElement)Content;
            Content = null;
            view.Loaded += (s, e) => { if (!initialized) { initialized = true; LoadAndScan(); } };
            return view;
        }
        private readonly Func<string, bool, Task> send;
        private MediaLibrary model = new MediaLibrary();
        private CancellationTokenSource work;
        private CancellationTokenSource previews = new CancellationTokenSource();
        private readonly HashSet<string> metadata = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> previewAttempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<LibraryItem> thumbnailOrder = new Queue<LibraryItem>();
        private bool closed, readOnly, initialized;
        private ICollectionView view;
        internal readonly DataGrid Rows;
        internal readonly TextBox Search;
        internal readonly ComboBox Favorites, Dates, Lengths, Duplicates;
        private readonly ComboBox folders;
        private readonly TextBox tags;
        private readonly TextBlock status, location;
        private readonly Button open, queue, favorite, saveTags, remember, relink, hide;
        private readonly List<Button> actions = new List<Button>();
        private LibraryItem Selected { get { return Rows.SelectedItem as LibraryItem; } }

        internal MediaLibraryWindow(string config, Func<string, bool, Task> send)
        {
            this.config = config;
            this.send = send;
            Title = UiText.Get("Local clip library");
            Width = 1040; Height = 620; MinWidth = 720; MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            var body = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
            Content = body;
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
            DockPanel.SetDock(header, Dock.Top);
            body.Children.Add(header);
            header.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            header.Children.Add(Label("Choose folders to index. Exported clips appear automatically.", 6));
            var sources = new WrapPanel();
            header.Children.Add(sources);
            folders = Picker(246);
            AddField(sources, "Indexed folders", folders);
            Add(sources, "Add folder…", AddFolder);
            Add(sources, "Remove folder", RemoveFolder);
            Add(sources, "Refresh library", Scan);
            Add(sources, "Restore hidden entries", RestoreHidden);
            Add(sources, "Verify duplicates", Verify);
            Add(sources, "Read durations", ReadDurations);
            var filters = new WrapPanel();
            header.Children.Add(filters);
            Search = new TextBox { MinWidth = 200, Margin = new Thickness(0, 2, 8, 4) };
            AddField(filters, "Search filenames and tags", Search);
            Favorites = Picker(122, "All clips", "Favorites only");
            AddField(filters, "Favorite filter", Favorites);
            Dates = Picker(130, "Any date", "Last 7 days", "Last 30 days", "Last 90 days");
            AddField(filters, "Date range", Dates);
            Lengths = Picker(130, "Any duration", "Under one minute", "One minute or more");
            AddField(filters, "Duration", Lengths);
            Duplicates = Picker(154, "All duplicate states", "Same size candidate", "Identical bytes");
            AddField(filters, "Duplicate filter", Duplicates);

            var footer = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            body.Children.Add(footer);
            var selection = new WrapPanel();
            footer.Children.Add(selection);
            tags = new TextBox { MinWidth = 215, MaxLength = 264, Margin = new Thickness(0, 0, 8, 4) };
            System.Windows.Automation.AutomationProperties.SetName(tags, UiText.Get("Tags, separated by commas"));
            selection.Children.Add(tags);
            saveTags = Add(selection, "Save tags", SaveTags);
            favorite = Add(selection, "Toggle favorite", ToggleFavorite);
            open = Add(selection, "Open clip", () => Open(false), true);
            queue = Add(selection, "Queue full clip", () => Open(true));
            var transfer = new WrapPanel();
            footer.Children.Add(transfer);
            Add(transfer, "Compare matches", Compare);
            remember = Add(transfer, "Remember exact identity", Remember);
            relink = Add(transfer, "Relink moved clip…", Relink);
            hide = Add(transfer, "Hide entry", HideEntry);
            var stop = new Button { Content = UiText.Get("Cancel scan"), Margin = new Thickness(0, 0, 7, 5) };
            stop.Click += (s, e) => work?.Cancel();
            transfer.Children.Add(stop);
            location = Label("", 0);
            location.TextTrimming = TextTrimming.CharacterEllipsis;
            footer.Children.Add(location);
            status = Label("Choose folders to index. Exported clips appear automatically.", 0);
            status.MinHeight = 20;
            footer.Children.Add(status);

            Rows = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, RowHeight = 54,
                CanUserAddRows = false, CanUserDeleteRows = false, EnableRowVirtualization = true,
                SelectionMode = DataGridSelectionMode.Single };
            Rows.Columns.Add(new DataGridTemplateColumn { Header = UiText.Get("Preview"), Width = 86,
                CellTemplate = ThumbnailTemplate() });
            Rows.Columns.Add(Column("Favorite", "Flag", "Favorite", new DataGridLength(62)));
            Rows.Columns.Add(Column("File", "Name", "Name", new DataGridLength(1, DataGridLengthUnitType.Star), 160));
            Rows.Columns.Add(Column("Tags", "Tags", "Tags", new DataGridLength(145)));
            Rows.Columns.Add(Column("Duration", "Duration", "DurationTicks", new DataGridLength(84)));
            Rows.Columns.Add(Column("Date", "Date", "ModifiedUtc", new DataGridLength(130)));
            Rows.Columns.Add(Column("File status", "FileState", "DuplicateKind", new DataGridLength(125)));
            body.Children.Add(Rows);
            Rows.LoadingRow += (s, e) => RequestPreview(e.Row.Item as LibraryItem);
            Rows.SelectionChanged += (s, e) => UpdateSelection();
            Rows.MouseDoubleClick += (s, e) =>
            { if (ItemsControl.ContainerFromElement(Rows, e.OriginalSource as DependencyObject) is DataGridRow) Open(false); };
            Rows.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && open.IsEnabled) { Open(false); e.Handled = true; } };
            Search.TextChanged += (s, e) => ApplyFilters();
            foreach (var filter in new[] { Favorites, Dates, Lengths, Duplicates })
                filter.SelectionChanged += (s, e) => ApplyFilters();
            Loaded += (s, e) => { if (!initialized) { initialized = true; LoadAndScan(); } };
            Closed += (s, e) => { closed = true; work?.Cancel(); previews.Cancel(); previews.Dispose(); };
            Draw();
        }

        private async void LoadAndScan()
        {
            await Work((snapshot, token) =>
            {
                var data = MediaLibrary.Load(config);
                data.Scan(MediaLibrary.KnownExports(token), token);
                return data;
            }, true);
        }

        private void Scan() { Change((snapshot, token) => snapshot.Scan(MediaLibrary.KnownExports(token), token)); }

        private void AddFolder()
        {
            if (readOnly || model.Folders.Count >= MediaLibrary.MaximumFolders)
            { status.Text = UiText.Get("The library can index up to 16 selected folders."); return; }
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = UiText.Get("Select a local recording folder.") })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                var path = Path.GetFullPath(dialog.SelectedPath);
                if (!MediaLibrary.ValidLocalPath(path)) { status.Text = UiText.Get("Choose a folder on a local drive."); return; }
                Change((snapshot, token) =>
                {
                    if (!snapshot.Folders.Contains(path, StringComparer.OrdinalIgnoreCase)) snapshot.Folders.Add(path);
                    snapshot.Scan(MediaLibrary.KnownExports(token), token);
                });
            }
        }

        private void RemoveFolder()
        {
            var path = folders.SelectedItem as string;
            if (path == null) return;
            Change((snapshot, token) =>
            {
                snapshot.Folders.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
                snapshot.Scan(MediaLibrary.KnownExports(token), token);
            });
        }

        private void RestoreHidden()
        {
            Change((snapshot, token) =>
            {
                snapshot.Hidden.Clear();
                snapshot.Scan(MediaLibrary.KnownExports(token), token);
            });
        }

        private void Verify()
        {
            Change((snapshot, token) => snapshot.VerifyDuplicates(token));
        }

        private async void ReadDurations()
        {
            await Work((snapshot, token) =>
            {
                foreach (var item in snapshot.Items.Where(row => !row.Missing && row.DurationTicks == 0 &&
                    RecentRecordings.Supported(row.Path)))
                {
                    token.ThrowIfCancellationRequested();
                    var details = RecentRecordings.DetailsAsync(item.Path, false, token).GetAwaiter().GetResult();
                    var current = MediaLibrary.Stat(item.Path);
                    if (current != null && item.SameStamp(current)) item.DurationTicks = details.Duration.Ticks;
                }
                return snapshot;
            });
        }

        private void SaveTags() { string value = MediaLibrary.CleanTags(tags.Text); EditSelected(row => row.Tags = value); }
        private void ToggleFavorite() { EditSelected(row => row.Favorite = !row.Favorite); }

        private void EditSelected(Action<LibraryItem> edit)
        {
            var key = Selected?.Path;
            if (key == null) return;
            Change((snapshot, token) => edit(snapshot.Items.Single(row => row.Path == key)));
        }

        private void HideEntry()
        {
            var key = Selected?.Path;
            if (key == null) return;
            Change((snapshot, token) =>
            {
                if (snapshot.Hidden.Count >= MediaLibrary.MaximumItems) snapshot.Hidden.RemoveAt(0);
                snapshot.Hidden.Add(key);
                snapshot.Items.RemoveAll(row => row.Path == key);
                snapshot.SetCandidates();
            });
        }

        private void Remember()
        {
            var picked = Selected;
            if (picked == null) return;
            if (picked.Bytes > MediaLibrary.HashBudget) { status.Text = UiText.Get("This file exceeds the 4 GiB verification budget."); return; }
            Change((snapshot, token) =>
            {
                var row = snapshot.Items.Single(item => item.Path == picked.Path);
                var hash = MediaLibrary.Hash(row, token);
                if (hash == null) throw new InvalidDataException(UiText.Get("The file changed or is still being written."));
                row.Identity = hash;
            });
        }

        private void Relink()
        {
            var picked = Selected;
            if (picked == null) return;
            var dialog = new Microsoft.Win32.OpenFileDialog { CheckFileExists = true, Title = UiText.Get("Relink moved clip…") };
            if (dialog.ShowDialog(DialogHost) != true) return;
            Change((snapshot, token) =>
            {
                var row = snapshot.Items.Single(item => item.Path == picked.Path);
                if (snapshot.Relink(row, dialog.FileName, token) == null)
                    throw new InvalidDataException(UiText.Get("Only an exact content match can replace the missing path."));
            });
        }

        private async void Open(bool queueOnly)
        {
            var item = Selected;
            if (item == null || item.Missing) return;
            try
            {
                if (!RecentRecordings.Supported(item.Path))
                {
                    if (MediaLibrary.Stat(item.Path) != null)
                        Process.Start(new ProcessStartInfo { FileName = item.Path, UseShellExecute = true });
                    return;
                }
                // Our own duration/thumbnail reader may momentarily hold the file.
                // Keep the exclusive readiness check, but tolerate a short-lived read lock.
                var ready = false;
                for (int attempt = 0; attempt < 9 && !ready; attempt++)
                {
                    if (attempt != 0) await Task.Delay(150).ConfigureAwait(false);
                    ready = await Task.Run(() => RecentRecordings.Ready(item.Path)).ConfigureAwait(false);
                }
                var dispatch = Dispatcher.InvokeAsync(new Func<Task>(async () =>
                {
                    if (closed) return;
                    if (!ready)
                    {
                        status.Text = UiText.Get("The file changed or is still being written.");
                        return;
                    }
                    await send(item.Path, queueOnly);
                }));
                await dispatch.Task.Unwrap().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception || ex is InvalidOperationException)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closed) status.Text = UiText.Get("The clip could not be opened or queued.");
                    }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (Dispatcher.HasShutdownStarted) { }
        }

        private void Compare()
        {
            var item = Selected;
            if (item == null || item.DuplicateKind == 0) { status.Text = UiText.Get("Select a duplicate candidate to compare."); return; }
            var candidates = model.Items.Where(row => !row.Missing && row.Bytes == item.Bytes).ToArray();
            var dialog = new Window { Owner = DialogHost, Title = UiText.Get("Compare matches"), Width = 660, Height = 350,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            var box = new ListBox { ItemsSource = candidates.Select(row => row.FileState + " · " + row.Path).ToArray() };
            var group = new DockPanel { Margin = new Thickness(16) };
            dialog.Content = group;
            var header = Label("Only full SHA-256 matches are marked identical. Nothing is deleted.", 7);
            DockPanel.SetDock(header, Dock.Top);
            group.Children.Add(header);
            var launch = new Button { Content = UiText.Get("Open selected"), Margin = new Thickness(0, 7, 0, 0) };
            launch.Click += (s, e) =>
            {
                if (box.SelectedIndex < 0) return;
                var path = candidates[box.SelectedIndex].Path;
                if (MediaLibrary.Stat(path) == null) { header.Text = UiText.Get("Missing"); return; }
                try { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); }
                catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
                { header.Text = UiText.Get("The clip could not be opened or queued."); }
            };
            DockPanel.SetDock(launch, Dock.Bottom);
            group.Children.Add(launch);
            group.Children.Add(box);
            dialog.ShowDialog();
        }

        private async void Change(Action<MediaLibrary, CancellationToken> change)
        {
            await Work((model, token) => { change(model, token); return model; });
        }

        private async Task Work(Func<MediaLibrary, CancellationToken, MediaLibrary> action, bool first = false)
        {
            if (closed || work != null || readOnly) return;
            var savedSelection = Selected?.Path;
            var snapshot = model.Clone();
            var handle = new CancellationTokenSource();
            work = handle;
            previews.Cancel(); previews.Dispose();
            previews = new CancellationTokenSource();
            metadata.Clear();
            previewAttempted.Clear();
            UpdateSelection();
            status.Text = UiText.Get("Checking library…");
            try
            {
                var updated = await Task.Run(() =>
                {
                    var library = action(snapshot, handle.Token);
                    handle.Token.ThrowIfCancellationRequested();
                    library.Save(config);
                    return library;
                }, handle.Token);
                if (closed) return;
                model = updated;
                Draw(savedSelection);
                status.Text = UiText.Format("{0} indexed clips (up to 1,000).", model.Items.Count);
            }
            catch (OperationCanceledException) { if (!closed) status.Text = UiText.Get("Library operation cancelled."); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException ||
                ex is InvalidDataException || ex is System.Xml.XmlException || ex is FormatException)
            {
                if (!closed)
                {
                    if (first) readOnly = true;
                    status.Text = ex is InvalidDataException && !first &&
                        (ex.Message == UiText.Get("Only an exact content match can replace the missing path.") ||
                         ex.Message == UiText.Get("The file changed or is still being written.")) ? ex.Message
                         : UiText.Get("The library could not be updated. No media files were changed.");
                }
            }
            finally
            {
                work = null;
                handle.Dispose();
                if (!closed) { UpdateSelection(); RequestVisiblePreviews(); }
            }
        }

        private void Draw(string selected = null)
        {
            var descriptions = view == null ? new SortDescription[0] : view.SortDescriptions.ToArray();
            folders.ItemsSource = model.Folders;
            folders.SelectedIndex = model.Folders.Count > 0 ? 0 : -1;
            thumbnailOrder.Clear();
            foreach (var item in model.Items.Where(item => item.Thumbnail != null))
            {
                if (thumbnailOrder.Count >= 80) item.Thumbnail = null;
                else thumbnailOrder.Enqueue(item);
            }
            Rows.ItemsSource = model.Items;
            view = CollectionViewSource.GetDefaultView(model.Items);
            using (view.DeferRefresh())
            {
                view.Filter = Matches;
                foreach (var direction in descriptions) view.SortDescriptions.Add(direction);
            }
            if (selected != null) Rows.SelectedItem = model.Items.FirstOrDefault(row => row.Path == selected);
            UpdateSelection();
        }

        private bool Matches(object value)
        {
            var row = (LibraryItem)value;
            var query = Search.Text.Trim();
            if (query.Length > 0 && row.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                (row.Tags ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (Favorites.SelectedIndex == 1 && !row.Favorite) return false;
            int range = Dates.SelectedIndex;
            if (range > 0 && row.ModifiedUtc < DateTime.UtcNow.AddDays(range == 1 ? -7 : range == 2 ? -30 : -90)) return false;
            int length = Lengths.SelectedIndex;
            if (length > 0 && (row.DurationTicks == 0 || (length == 1) != (row.DurationTicks < TimeSpan.TicksPerMinute))) return false;
            return Duplicates.SelectedIndex == 0 || Duplicates.SelectedIndex == row.DuplicateKind;
        }

        private void ApplyFilters()
        {
            if (view == null) return;
            view.Refresh();
            UpdateSelection();
        }

        private async void RequestPreview(LibraryItem row)
        {
            if (closed || work != null || row == null || row.Missing || row.Thumbnail != null ||
                !RecentRecordings.Supported(row.Path) || metadata.Count >= 30 || !previewAttempted.Add(row.Path)) return;
            metadata.Add(row.Path);
            var token = previews.Token;
            try
            {
                var details = await RecentRecordings.DetailsAsync(row.Path, true, token);
                if (token.IsCancellationRequested || closed || !model.Items.Contains(row)) return;
                row.DurationTicks = details.Duration.Ticks;
                row.Thumbnail = details.Thumbnail;
                if (row.Thumbnail != null)
                {
                    thumbnailOrder.Enqueue(row);
                    while (thumbnailOrder.Count > 80) thumbnailOrder.Dequeue().Thumbnail = null;
                }
                row.RefreshPresentation();
            }
            catch (OperationCanceledException) { }
            finally { if (!token.IsCancellationRequested) metadata.Remove(row.Path); }
        }

        private void RequestVisiblePreviews()
        {
            for (int i = 0; i < Rows.Items.Count && i < 32; i++)
            {
                var row = Rows.ItemContainerGenerator.ContainerFromIndex(i) as DataGridRow;
                if (row != null) RequestPreview(row.Item as LibraryItem);
            }
        }

        private void UpdateSelection()
        {
            if (Rows == null) return;
            var row = Selected;
            bool available = row != null && !row.Missing;
            bool idle = work == null && !readOnly;
            foreach (var action in actions) action.IsEnabled = idle;
            open.IsEnabled = available;
            queue.IsEnabled = available && RecentRecordings.Supported(row.Path);
            saveTags.IsEnabled = favorite.IsEnabled = hide.IsEnabled = idle && row != null;
            remember.IsEnabled = idle && available;
            relink.IsEnabled = idle && row != null && row.Missing && row.Identity != null;
            tags.Text = row?.Tags ?? "";
            location.Text = row?.Path ?? "";
            location.ToolTip = row?.Path;
        }

        private static TextBlock Label(string text, double bottom)
        {
            var block = new TextBlock { Text = UiText.Get(text), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom) };
            block.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            return block;
        }

        private static ComboBox Picker(double width, params string[] labels)
        {
            return new ComboBox { Width = width, Margin = new Thickness(0, 2, 8, 4),
                ItemsSource = labels.Select(UiText.Get).ToArray(), SelectedIndex = labels.Length == 0 ? -1 : 0 };
        }

        private static void AddField(Panel parent, string label, Control field)
        {
            var panel = new StackPanel();
            System.Windows.Automation.AutomationProperties.SetName(field, UiText.Get(label));
            panel.Children.Add(Label(label, 0));
            panel.Children.Add(field);
            parent.Children.Add(panel);
        }

        private Button Add(Panel parent, string text, Action action, bool primary = false)
        {
            var button = new Button { Content = UiText.Get(text), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 7, 5) };
            if (primary) button.SetResourceReference(StyleProperty, "UiPrimaryButton");
            button.Click += (s, e) => action();
            actions.Add(button);
            parent.Children.Add(button);
            return button;
        }

        private static DataGridTextColumn Column(string label, string property, string sort, DataGridLength width, double min = 0)
        {
            return new DataGridTextColumn { Header = UiText.Get(label), Binding = new Binding(property), SortMemberPath = sort,
                Width = width, MinWidth = min };
        }

        private static DataTemplate ThumbnailTemplate()
        {
            var image = new FrameworkElementFactory(typeof(Image));
            image.SetBinding(Image.SourceProperty, new Binding("Thumbnail"));
            image.SetValue(FrameworkElement.WidthProperty, 76d);
            image.SetValue(FrameworkElement.HeightProperty, 44d);
            return new DataTemplate { VisualTree = image };
        }
    }

    public partial class MainWindow
    {
        private MediaLibraryWindow mediaLibraryWindow;

        private void OpenMediaLibrary(object sender, RoutedEventArgs args)
        {
            if (TryShowAdvancedDestination(WorkspaceDestination.Media)) return;
            if (mediaLibraryWindow != null) { mediaLibraryWindow.Activate(); return; }
            mediaLibraryWindow = new MediaLibraryWindow(MediaLibrary.DefaultPath, async (path, queueOnly) =>
            {
                if (queueOnly) { await QueueRecordingAsync(path); ButtonEncode_Click(null, null); }
                else { OpenProjectSource(path); mediaLibraryWindow?.Close(); Activate(); }
            }) { Owner = this };
            mediaLibraryWindow.Closed += (s, e) => mediaLibraryWindow = null;
            mediaLibraryWindow.Show();
        }
    }
}
