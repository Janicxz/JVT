using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JVTWpf
{
    public partial class RecentRecordingsWindow : Window
    {
        private readonly string settingsFile;
        private readonly RecordingFolders settings;
        private readonly Action<string> open;
        private readonly Func<string, Task> queue;
        private Func<string[], Task> batchExport;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        private readonly DispatcherTimer debounce;
        private readonly DispatcherTimer periodic;
        private List<RecordingItem> items = new List<RecordingItem>();
        private bool scanning, refreshAgain, closed, dragging;
        private Point dragOrigin;

        internal RecentRecordingsWindow(string settingsFile, Action<string> open, Func<string, Task> queue)
        {
            InitializeComponent();
            this.settingsFile = settingsFile;
            this.open = open;
            this.queue = queue;
            settings = RecordingFolders.Load(settingsFile);
            debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RecentRecordings.SettleMilliseconds + 150) };
            debounce.Tick += (s, e) => { debounce.Stop(); Refresh(); };
            periodic = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            periodic.Tick += (s, e) => { if (settings.Paths.Count > 0) Refresh(); };
            UpdateFolderPicker();
            loadOnStartup.IsChecked = settings.LoadOnStartup;
            loadOnStartup.Checked += (s, e) => SaveStartup();
            loadOnStartup.Unchecked += (s, e) => SaveStartup();
            Loaded += (s, e) => { ResetWatchers(); periodic.Start(); Refresh(); };
            Closed += (s, e) =>
            {
                closed = true;
                lifetime.Cancel();
                debounce.Stop();
                periodic.Stop();
                DisposeWatchers();
            };
        }

        internal void EnableBatchExport(Func<string[], Task> batch)
        {
            batchExport = batch;
            batchExportButton.Visibility = Visibility.Visible;
        }

        private async void BatchSelected(object sender, RoutedEventArgs e)
        {
            if (batchExport == null) return;
            var selected = recordingList.SelectedItems.OfType<RecordingItem>().Select(item => item.Path).ToArray();
            if (selected.Length == 0) return;
            batchExportButton.IsEnabled = false;
            try { await batchExport(selected); }
            catch (Exception ex) { if (!closed) status.Text = UiText.Get(ex.Message); }
            finally { if (!closed) batchExportButton.IsEnabled = true; }
        }

        private void UpdateFolderPicker()
        {
            folderPicker.ItemsSource = settings.Paths.ToList();
            folderPicker.SelectedIndex = settings.Paths.Count > 0 ? 0 : -1;
        }

        private void SaveStartup()
        {
            settings.LoadOnStartup = loadOnStartup.IsChecked == true;
            Save();
        }

        private bool Save()
        {
            try { settings.Save(settingsFile); return true; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { status.Text = UiText.Get("Couldn't save recording folders: ") + ex.Message; return false; }
        }

        private void AddFolder(object sender, RoutedEventArgs e)
        {
            if (settings.Paths.Count >= 20) { status.Text = UiText.Get("Remove a folder before adding another (maximum 20)."); return; }
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = UiText.Get("Pick a recording folder such as your OBS, NVIDIA, Steam, or Videos folder."),
                ShowNewFolderButton = false
            })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                string path = Path.GetFullPath(dialog.SelectedPath);
                if (settings.Paths.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
                settings.Paths.Add(path);
                if (!Save()) { settings.Paths.Remove(path); return; }
                UpdateFolderPicker();
                folderPicker.SelectedItem = path;
                ResetWatchers();
                Refresh();
            }
        }

        private void RemoveFolder(object sender, RoutedEventArgs e)
        {
            string path = folderPicker.SelectedItem as string;
            if (path == null) return;
            int index = settings.Paths.IndexOf(path);
            settings.Paths.RemoveAt(index);
            if (!Save()) { settings.Paths.Insert(index, path); return; }
            UpdateFolderPicker();
            ResetWatchers();
            Refresh();
        }

        private void ResetWatchers()
        {
            DisposeWatchers();
            foreach (string path in settings.Paths)
            {
                if (!Directory.Exists(path)) continue;
                FileSystemWatcher watcher = null;
                try
                {
                    watcher = new FileSystemWatcher(path)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                    };
                    watcher.Created += WatcherChanged;
                    watcher.Changed += WatcherChanged;
                    watcher.Deleted += WatcherChanged;
                    watcher.Renamed += WatcherChanged;
                    watcher.Error += (s, e) => ScheduleRefresh();
                    watcher.EnableRaisingEvents = true;
                    watchers.Add(watcher);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    if (watcher != null) watcher.Dispose();
                }
            }
        }

        private void WatcherChanged(object sender, FileSystemEventArgs e) { ScheduleRefresh(); }
        private void ScheduleRefresh()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (closed) return;
                debounce.Stop();
                debounce.Start();
            }));
        }

        private void DisposeWatchers()
        {
            foreach (var watcher in watchers) watcher.Dispose();
            watchers.Clear();
        }

        private void RefreshClicked(object sender, RoutedEventArgs e) { ResetWatchers(); Refresh(); }

        private async void Refresh()
        {
            if (closed) return;
            if (scanning) { refreshAgain = true; return; }
            scanning = true;
            var roots = settings.Paths.ToArray();
            try
            {
                var files = await Task.Run(() => RecentRecordings.Scan(roots)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => ApplyFiles(files)).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                await Dispatcher.InvokeAsync(() => { if (!closed) status.Text = UiText.Get("Couldn't refresh recordings: ") + ex.Message; }).Task.ConfigureAwait(false);
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    scanning = false;
                    if (refreshAgain) { refreshAgain = false; Refresh(); }
                }).Task.ConfigureAwait(false);
            }
        }

        private void ApplyFiles(List<RecordingItem> files)
        {
            if (closed) return;
            var selected = new HashSet<string>(recordingList.SelectedItems.OfType<RecordingItem>().Select(item => item.Path), StringComparer.OrdinalIgnoreCase);
            var cache = items.ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
            files = files.Select(item =>
            {
                RecordingItem old;
                return cache.TryGetValue(item.Path, out old) && old.ModifiedUtc == item.ModifiedUtc &&
                    old.Bytes == item.Bytes ? old : item;
            }).ToList();
            if (!items.SequenceEqual(files))
            {
                items = files;
                recordingList.ItemsSource = items;
                foreach (var item in items.Where(item => selected.Contains(item.Path))) recordingList.SelectedItems.Add(item);
                if (recordingList.SelectedItems.Count == 0) recordingList.SelectedItem = items.FirstOrDefault();
            }
            status.Text = settings.Paths.Count == 0 ? UiText.Get("Add a recording folder to get started.")
                : items.Count == 0 ? UiText.Get("No finished recordings found. Files still being written are hidden.")
                : UiText.Format("{0} finished recording(s) · newest first", items.Count);
        }

        private void RowLoaded(object sender, RoutedEventArgs e) { LoadRow(((FrameworkElement)sender).DataContext as RecordingItem); }

        private void RowChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (((FrameworkElement)sender).IsLoaded) LoadRow(e.NewValue as RecordingItem);
        }

        private async void LoadRow(RecordingItem item)
        {
            if (closed || item == null || item.MetadataRequested) return;
            item.MetadataRequested = true;
            try
            {
                var details = await RecentRecordings.DetailsAsync(item.Path, true, lifetime.Token).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!closed) item.SetDetails(details);
                }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }

        private void OpenDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (FindRow(e.OriginalSource as DependencyObject) != null) OpenSelected(sender, e);
        }

        private void OpenSelected(object sender, RoutedEventArgs e)
        {
            var item = recordingList.SelectedItem as RecordingItem;
            if (item == null) return;
            if (!RecentRecordings.Ready(item.Path)) { status.Text = UiText.Get("That recording is no longer ready to open."); Refresh(); return; }
            open(item.Path);
        }

        private async void QueueSelected(object sender, RoutedEventArgs e)
        {
            var item = recordingList.SelectedItem as RecordingItem;
            if (item == null) return;
            try
            {
                await queue(item.Path).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => { if (!closed) status.Text = UiText.Format("Queued {0}.", item.Name); }).Task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await Dispatcher.InvokeAsync(() => { if (!closed) status.Text = UiText.Get(ex.Message); }).Task.ConfigureAwait(false);
            }
        }

        private void RememberDrag(object sender, MouseButtonEventArgs e)
        {
            dragOrigin = e.GetPosition(recordingList);
            dragging = FindRow(e.OriginalSource as DependencyObject) != null;
        }

        private void DragRecording(object sender, MouseEventArgs e)
        {
            if (!dragging || e.LeftButton != MouseButtonState.Pressed) return;
            Point now = e.GetPosition(recordingList);
            if (Math.Abs(now.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(now.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragging = false;
            var item = recordingList.SelectedItem as RecordingItem;
            if (item != null && RecentRecordings.Ready(item.Path))
                DragDrop.DoDragDrop(recordingList, new DataObject(DataFormats.FileDrop, new[] { item.Path }), DragDropEffects.Copy);
        }

        private static ListViewItem FindRow(DependencyObject source)
        {
            for (var item = source; item != null; item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
                if (item is ListViewItem) return (ListViewItem)item;
            return null;
        }
    }
}
