using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class RecordingSetupWizard : Window
    {
        private readonly FFmpegSetupWindow repair;
        private readonly TabControl steps = new TabControl();
        private readonly string[] stepLabels = { "Dependencies", "Recording apps", "Search locations", "Review and finish" };
        private readonly List<CheckBox> appChoices = new List<CheckBox>();
        private readonly List<CheckBox> folderChoices = new List<CheckBox>();
        private readonly List<CheckBox> driveChoices = new List<CheckBox>();
        private readonly StackPanel folderList = new StackPanel();
        private readonly StackPanel reviewList = new StackPanel();
        private readonly TextBlock searchStatus = Note("");
        private readonly TextBlock reviewStatus = Note("");
        private readonly TextBlock restartStatus = Note("Playback libraries installed. Finish setup and JVT will restart to load them.");
        private readonly CheckBox recent = new CheckBox();
        private readonly CheckBox library = new CheckBox();
        private readonly CheckBox watch = new CheckBox();
        private readonly CheckBox load = new CheckBox();
        private readonly Button back, next, skip, search, cancelSearch;
        private readonly string preferenceFile, recentFile, libraryFile;
        private readonly RecordingSetupPreferences preferences;
        private CancellationTokenSource scanning;
        private bool dependenciesReady, settingPage, closed;
        private int highestVisited;
        private int page;
        internal bool Applied { get; private set; }
        internal bool RestartAfterSetup { get; private set; }

        internal RecordingSetupWizard(string startupError = null) : this(startupError, false) { }

        internal RecordingSetupWizard(string startupError, bool restartAfterPlaybackSetup) : this(FFmpegRuntime.InstallationRoot,
            RecordingSetupPreferences.DefaultPath, RecordingFolders.DefaultPath, MediaLibrary.DefaultPath, startupError, restartAfterPlaybackSetup) { }

        internal RecordingSetupWizard(string runtime, string preference, string recentPath, string libraryPath, string startupError)
            : this(runtime, preference, recentPath, libraryPath, startupError, false) { }

        internal RecordingSetupWizard(string runtime, string preference, string recentPath, string libraryPath, string startupError, bool restartAfterPlaybackSetup)
        {
            preferenceFile = preference;
            recentFile = recentPath;
            libraryFile = libraryPath;
            preferences = RecordingSetupPreferences.Load(preferenceFile);
            Title = UiText.Get("Setup wizard");
            Width = Math.Min(820, SystemParameters.WorkArea.Width);
            Height = Math.Min(620, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            NameScope.SetNameScope(this, new NameScope());

            var root = new DockPanel { Margin = new Thickness(14) };
            Content = root;
            var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 7, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            restartStatus.Visibility = Visibility.Collapsed;
            restartStatus.FontWeight = FontWeights.SemiBold;
            restartStatus.SetResourceReference(TextBlock.ForegroundProperty, "UiText");
            System.Windows.Automation.AutomationProperties.SetAutomationId(restartStatus, "recordingSetupRestartNotice");
            DockPanel.SetDock(restartStatus, Dock.Bottom);
            root.Children.Add(restartStatus);
            footer.Children.Add(Button("Cancel", Close, "cancelRecordingSetup"));
            back = Button("Back", () => OpenStep(page - 1), "backRecordingSetup");
            next = Button("Next", () => { if (page == 3) Finish(false); else OpenStep(page + 1); }, "nextRecordingSetup");
            skip = Button("Skip optional setup", () => Finish(true), "skipRecordingSetup");
            footer.Children.Add(back);
            footer.Children.Add(skip);
            footer.Children.Add(next);
            root.Children.Add(steps);

            repair = new FFmpegSetupWindow(runtime, startupError, true, restartAfterPlaybackSetup);
            repair.DependenciesChecked += ready => { dependenciesReady = ready; if (!ready) highestVisited = 0; UpdateButtons(); };
            var dependencyPanel = new DockPanel();
            TextBlock startupNotice = null;
            if (!string.IsNullOrWhiteSpace(startupError))
            {
                var error = Note(startupError);
                DockPanel.SetDock(error, Dock.Top);
                dependencyPanel.Children.Add(error);
                startupNotice = error;
            }
            repair.DependenciesChecked += ready =>
            {
                if (ready && startupNotice != null) startupNotice.Visibility = Visibility.Collapsed;
            };
            dependencyPanel.Children.Add(repair.TakeContentForWizard());
            AddStep(1, "Dependencies", dependencyPanel);

            var apps = Panel("Which recording apps do you use?", "Choose any that apply. These are suggestions, not detected installations.");
            foreach (var name in RecordingDiscovery.Apps)
            {
                var box = Choice(name, preferences.Apps.Contains(name));
                box.Tag = name;
                apps.Children.Add(box);
                appChoices.Add(box);
            }
            AddStep(2, "Recording apps", Scroll(apps));

            var locations = Panel("Where are your gameplay recordings?", "Review suggested locations or choose where to look. No drive is searched automatically.");
            locations.Children.Add(folderList);
            locations.Children.Add(Button("Add folder…", AddManualFolder, "addRecordingSetupFolder"));
            locations.Children.Add(Heading("Optional drive search"));
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable))
            {
                try
                {
                    if (!drive.IsReady) continue;
                    var box = Choice(drive.Name + (string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "" : " · " + drive.VolumeLabel), false);
                    box.Tag = drive.RootDirectory.FullName;
                    driveChoices.Add(box);
                    locations.Children.Add(box);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            var scanButtons = new WrapPanel();
            search = Button("Find recording folders", async () => await ScanFoldersAsync(), "findRecordingSetupFolders");
            cancelSearch = Button("Cancel search", () => scanning?.Cancel(), "cancelRecordingSetupSearch");
            scanButtons.Children.Add(search);
            scanButtons.Children.Add(cancelSearch);
            locations.Children.Add(scanButtons);
            locations.Children.Add(searchStatus);
            AddStep(3, "Search locations", Scroll(locations));

            var review = Panel("Review your settings", "Only checked folders and options are applied. Existing locations are kept.");
            review.Children.Add(reviewList);
            SetChoice(recent, "Add to Recent recordings", true);
            SetChoice(library, "Also index in Media library", false);
            SetChoice(load, "Load newest recording on startup", false);
            SetChoice(watch, "Watch approved folders for new recordings", false);
            foreach (var box in new[] { recent, library, load, watch }) review.Children.Add(box);
            review.Children.Add(reviewStatus);
            AddStep(4, "Review and finish", Scroll(review));
            steps.SelectedIndex = 0;
            steps.SelectionChanged += (s, e) =>
            {
                if (settingPage || e.Source != steps) return;
                int target = steps.SelectedIndex;
                if (target >= 0 && target <= highestVisited && (dependenciesReady || target == 0)) OpenStep(target);
                else { settingPage = true; steps.SelectedIndex = page; settingPage = false; }
            };
            foreach (var candidate in RecordingFolders.Load(recentFile).Paths)
                AddCandidate(new RecordingFolderCandidate(candidate, UiText.Get("Existing Recent recordings folder")), true);
            foreach (var candidate in preferences.WatchFolders)
                AddCandidate(new RecordingFolderCandidate(candidate, UiText.Get("Existing watched recording folder")), false);
            try
            {
                foreach (var candidate in MediaLibrary.Load(libraryFile).Folders)
                    AddCandidate(new RecordingFolderCandidate(candidate, UiText.Get("Existing media library folder")), false);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.Serialization.SerializationException)
            { reviewStatus.Text = ex.Message; }
            PreviewKeyDown += (s, e) =>
            { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } };
            Closing += (s, e) => { if (repair.CancelInstallForClose()) e.Cancel = true; };
            Closed += (s, e) => { closed = true; scanning?.Cancel(); repair.Close(); };
            UpdateButtons();
        }

        private void AddStep(int number, string label, FrameworkElement content)
        {
            steps.Items.Add(new TabItem { Header = number + " · " + UiText.Get(label), Content = content });
        }

        private Button Button(string label, Action action, string id = null)
        {
            var button = new Button { Content = UiText.Get(label), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 4) };
            if (id != null)
            {
                button.Name = id;
                RegisterName(id, button);
                System.Windows.Automation.AutomationProperties.SetAutomationId(button, id);
            }
            button.Click += (s, e) => action();
            return button;
        }

        private static TextBlock Note(string value)
        {
            var item = new TextBlock { Text = UiText.Get(value), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 7) };
            item.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            return item;
        }

        private static TextBlock Heading(string value)
        {
            return new TextBlock { Text = UiText.Get(value), FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 7, 0, 5) };
        }

        private static StackPanel Panel(string heading, string description)
        {
            var panel = new StackPanel { Margin = new Thickness(15) };
            panel.Children.Add(Heading(heading));
            panel.Children.Add(Note(description));
            return panel;
        }

        private static ScrollViewer Scroll(FrameworkElement element)
        {
            return new ScrollViewer { Content = element, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private static void SetChoice(CheckBox box, string label, bool isChecked)
        {
            box.Content = UiText.Get(label);
            box.Margin = new Thickness(0, 4, 0, 4);
            box.IsChecked = isChecked;
        }

        private static CheckBox Choice(string label, bool isChecked)
        {
            var box = new CheckBox();
            SetChoice(box, label, isChecked);
            return box;
        }

        private void UpdateButtons()
        {
            for (int i = 0; i < steps.Items.Count; i++)
            {
                var tab = (TabItem)steps.Items[i];
                tab.IsEnabled = i == 0 || (dependenciesReady && i <= highestVisited && scanning == null);
                tab.Header = (i + 1) + " · " + UiText.Get(stepLabels[i]) + (dependenciesReady && i < highestVisited ? " ✓" : "");
            }
            back.IsEnabled = page > 0 && scanning == null;
            next.IsEnabled = dependenciesReady && scanning == null;
            bool willRestart = dependenciesReady && repair.PlaybackInstalledForRestart;
            restartStatus.Visibility = willRestart ? Visibility.Visible : Visibility.Collapsed;
            next.Content = UiText.Get(page == 3 ? (willRestart ? "Apply and restart" : "Apply setup") : "Next");
            skip.Content = UiText.Get(willRestart ? "Skip optional setup and restart" : "Skip optional setup");
            skip.IsEnabled = dependenciesReady && scanning == null;
            search.IsEnabled = scanning == null;
            cancelSearch.IsEnabled = scanning != null;
        }

        private void OpenStep(int target)
        {
            if (target < 0 || target > 3 || (!dependenciesReady && target != 0) || scanning != null) return;
            page = target;
            highestVisited = Math.Max(highestVisited, target);
            if (target == 2)
                foreach (var row in RecordingDiscovery.Suggest(CheckedApps(), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))) AddCandidate(row, false);
            if (target == 3)
            {
                reviewList.Children.Clear();
                var selected = CheckedFolders();
                if (selected.Length == 0) reviewList.Children.Add(Note("No recording folders selected."));
                foreach (var folder in selected) reviewList.Children.Add(new TextBlock { Text = folder, TextWrapping = TextWrapping.Wrap });
            }
            settingPage = true;
            UpdateButtons();
            steps.SelectedIndex = target;
            settingPage = false;
        }

        private string[] CheckedApps() { return appChoices.Where(box => box.IsChecked == true).Select(box => (string)box.Tag).ToArray(); }
        private string[] CheckedFolders() { return folderChoices.Where(box => box.IsChecked == true).Select(box => (string)box.Tag).ToArray(); }

        private void AddCandidate(RecordingFolderCandidate candidate, bool approved)
        {
            string path = RecordingDiscovery.Canonical(candidate.Folder);
            if (path == null || path.Length <= 3 || folderChoices.Count >= 150 ||
                folderChoices.Any(existing => StringComparer.OrdinalIgnoreCase.Equals(existing.Tag as string, path))) return;
            var box = Choice("", approved);
            box.Tag = path;
            box.Content = new TextBlock { Text = path + " · " + candidate.Reason + (Directory.Exists(path) ? "" : " · " + UiText.Get("Missing")),
                TextWrapping = TextWrapping.Wrap };
            box.IsEnabled = Directory.Exists(path);
            if (!box.IsEnabled) box.IsChecked = false;
            folderChoices.Add(box);
            folderList.Children.Add(box);
        }

        private void AddManualFolder()
        {
            using (var picker = new System.Windows.Forms.FolderBrowserDialog { Description = UiText.Get("Select a local recording folder.") })
                if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    AddCandidate(new RecordingFolderCandidate(picker.SelectedPath, UiText.Get("Manually selected folder")), true);
        }

        private async Task ScanFoldersAsync()
        {
            if (scanning != null) return;
            var roots = driveChoices.Where(box => box.IsChecked == true).Select(box => (string)box.Tag).ToArray();
            if (roots.Length == 0) { searchStatus.Text = UiText.Get("Choose a local drive to search."); return; }
            var apps = CheckedApps();
            var token = new CancellationTokenSource();
            scanning = token;
            UpdateButtons();
            searchStatus.Text = UiText.Get("Searching selected drives…");
            try
            {
                var progress = new Progress<int>(count =>
                { if (!closed && scanning == token) searchStatus.Text = UiText.Format("Checked {0} folders…", count); });
                var found = await Task.Run(() => RecordingDiscovery.Search(roots, apps, progress, token.Token), token.Token);
                if (closed) return;
                foreach (var candidate in found) AddCandidate(candidate, false);
                searchStatus.Text = UiText.Format("Found {0} candidate folders. Check only the ones you want.", found.Count);
            }
            catch (OperationCanceledException) { if (!closed) searchStatus.Text = UiText.Get("Search cancelled."); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            { if (!closed) searchStatus.Text = ex.Message; }
            finally
            {
                scanning = null;
                token.Dispose();
                if (!closed) UpdateButtons();
            }
        }

        private void Finish(bool skipAll)
        {
            if (!dependenciesReady || scanning != null || (!skipAll && page != 3)) return;
            try
            {
                var selected = skipAll ? new string[0] : CheckedFolders().Where(Directory.Exists).ToArray();
                var recorded = RecordingFolders.Load(recentFile);
                var indexed = !skipAll && library.IsChecked == true && selected.Length != 0 ? MediaLibrary.Load(libraryFile) : null;
                if (!skipAll)
                {
                    if (recent.IsChecked == true) recorded.Paths = RecordingSetupPreferences.MergePaths(recorded.Paths, selected, 20);
                    if (load.IsChecked == true && recorded.Paths.Count > 0) recorded.LoadOnStartup = true;
                    if (watch.IsChecked == true) preferences.WatchFolders = RecordingSetupPreferences.MergePaths(preferences.WatchFolders, selected, 20);
                    if (indexed != null) indexed.Folders = RecordingSetupPreferences.MergePaths(indexed.Folders, selected, MediaLibrary.MaximumFolders);
                    preferences.Apps = CheckedApps().ToList();
                }
                var writes = new List<KeyValuePair<string, Action<string>>>();
                if (!skipAll && (recent.IsChecked == true && selected.Length != 0 || load.IsChecked == true && recorded.Paths.Count > 0))
                    writes.Add(new KeyValuePair<string, Action<string>>(recentFile, recorded.Save));
                if (indexed != null) writes.Add(new KeyValuePair<string, Action<string>>(libraryFile, indexed.Save));
                preferences.Completed = true;
                writes.Add(new KeyValuePair<string, Action<string>>(preferenceFile, preferences.Save));
                RecordingSetupPreferences.Commit(writes);
                Applied = true;
                RestartAfterSetup = repair.PlaybackInstalledForRestart;
                DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.Serialization.SerializationException)
            {
                reviewStatus.Text = ex.Message;
                OpenStep(3);
            }
        }
    }
}
