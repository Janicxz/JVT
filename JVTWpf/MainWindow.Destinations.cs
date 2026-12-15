using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private enum WorkspaceDestination { Editor, Media, Exports, Settings }
        private WorkspaceDestination currentDestination;
        private WorkspaceDestination rememberedAdvancedDestination;
        private bool updatingDestination;
        private bool resumeSourceAfterNavigation;
        private Task pendingSourcePause = Task.CompletedTask;
        private int navigationRevision;
        private readonly Dictionary<WorkspaceDestination, FrameworkElement> advancedBodies =
            new Dictionary<WorkspaceDestination, FrameworkElement>();
        private MediaLibraryWindow dockedMediaLibrary;
        private ExportQueueWindow dockedExportQueue;
        private ExportHistoryWindow dockedExportHistory;
        private ListBox projectMediaRows;
        private TextBox projectMediaSearch;
        private TextBlock projectMediaStatus;

        private void InitializeAdvancedDestinations()
        {
            editorWorkspace.Checked += (s, e) => ShowDestination(WorkspaceDestination.Editor);
            mediaWorkspace.Checked += (s, e) => ShowDestination(WorkspaceDestination.Media);
            exportsWorkspace.Checked += (s, e) => ShowDestination(WorkspaceDestination.Exports);
            settingsWorkspace.Checked += (s, e) => ShowDestination(WorkspaceDestination.Settings);
            Closed += (s, e) =>
            {
                advancedWorkspaceHost.Content = null;
                dockedMediaLibrary?.Close();
                dockedExportQueue?.Close();
                dockedExportHistory?.Close();
            };
        }

        private void RefreshAdvancedDestinations()
        {
            bool enabled = workspaceLayout.Unified && workspaceMode == WorkspaceMode.Advanced;
            advancedNavigation.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            bool showEditor = !enabled || currentDestination == WorkspaceDestination.Editor;
            editorWorkspaceBody.Visibility = showEditor ? Visibility.Visible : Visibility.Hidden;
            advancedWorkspaceHost.Visibility = showEditor ? Visibility.Collapsed : Visibility.Visible;
            if (!showEditor) queueHost.Visibility = queueSplitter.Visibility = Visibility.Hidden;
            updatingDestination = true;
            editorWorkspace.IsChecked = currentDestination == WorkspaceDestination.Editor;
            mediaWorkspace.IsChecked = currentDestination == WorkspaceDestination.Media;
            exportsWorkspace.IsChecked = currentDestination == WorkspaceDestination.Exports;
            settingsWorkspace.IsChecked = currentDestination == WorkspaceDestination.Settings;
            updatingDestination = false;
        }

        private bool TryShowAdvancedDestination(WorkspaceDestination target)
        {
            if (!(workspaceLayout.Unified && workspaceMode == WorkspaceMode.Advanced)) return false;
            ShowDestination(target);
            return true;
        }

        private void ShowDestination(WorkspaceDestination target)
        {
            if (updatingDestination || currentDestination == target) return;
            if (target != WorkspaceDestination.Editor &&
                (!workspaceLayout.Unified || workspaceMode != WorkspaceMode.Advanced || !CommitQueueEdit()))
            {
                RefreshAdvancedDestinations();
                return;
            }
            var from = currentDestination;
            currentDestination = target;
            managerWindow?.RefreshQuickScope();
            int request = ++navigationRevision;
            if (from == WorkspaceDestination.Editor)
            {
                CancelSourceScrub();
                if (dockedSequence != null) dockedSequence.PauseForWorkspace();
                if (sourcePlayback.IsOpen && detachedPreview == null)
                {
                    resumeSourceAfterNavigation = sourcePlayback.IsPlaying;
                    pendingSourcePause = resumeSourceAfterNavigation ? sourcePlayback.PauseAsync() : Task.CompletedTask;
                }
            }
            if (target == WorkspaceDestination.Editor)
            {
                advancedWorkspaceHost.Content = null;
                ApplyWorkspaceGeometry();
                if (dockedSequence != null) dockedSequence.ResumeForWorkspace();
                if (resumeSourceAfterNavigation)
                {
                    resumeSourceAfterNavigation = false;
                    ResumeEditorSource(request);
                }
                return;
            }
            FrameworkElement view;
            if (!advancedBodies.TryGetValue(target, out view))
            {
                view = target == WorkspaceDestination.Media ? CreateMediaWorkspace() :
                    target == WorkspaceDestination.Exports ? CreateExportsWorkspace() : CreateSettingsWorkspace();
                advancedBodies[target] = view;
            }
            advancedWorkspaceHost.Content = view;
            RefreshAdvancedDestinations();
        }

        private async void ResumeEditorSource(int request)
        {
            try
            {
                await pendingSourcePause;
                if (!closing && sourcePlayback.IsOpen && currentDestination == WorkspaceDestination.Editor && navigationRevision == request)
                    await sourcePlayback.PlayAsync();
            }
            catch (Exception ex) { if (!closing) workspaceStatus.Text = ex.Message; }
        }

        private void PauseSourceIfNotInEditor()
        {
            if (currentDestination != WorkspaceDestination.Editor && detachedPreview == null)
            {
                resumeSourceAfterNavigation = true;
                pendingSourcePause = sourcePlayback.PauseAsync();
            }
        }

        private FrameworkElement CreateMediaWorkspace()
        {
            var tabs = new TabControl { Margin = new Thickness(10, 4, 10, 7) };
            var project = new DockPanel { Margin = new Thickness(12) };
            var controls = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) };
            DockPanel.SetDock(controls, Dock.Top);
            project.Children.Add(controls);
            DestinationButton(controls, "Add recordings…", ChooseProjectSources);
            DestinationButton(controls, "Open in editor", OpenSelectedProjectSource);
            DestinationButton(controls, "Queue full recording", async () =>
            {
                var selected = projectMediaRows.SelectedItem as ProjectSource;
                if (selected == null || !File.Exists(selected.Path)) return;
                await QueueRecordingAsync(selected.Path);
            });
            DestinationButton(controls, "Remove project reference", RemoveSelectedProjectSource);
            DestinationButton(controls, "Recent recordings…", ShowRecentRecordings);
            projectMediaStatus = new TextBlock { Text = UiText.Get("Drop files here to add project references without opening or queuing them."),
                Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(projectMediaStatus, Dock.Bottom);
            project.Children.Add(projectMediaStatus);
            var search = projectMediaSearch = new TextBox { MinWidth = 210, Margin = new Thickness(6, 0, 0, 5) };
            System.Windows.Automation.AutomationProperties.SetName(search, UiText.Get("Search project media"));
            controls.Children.Add(new TextBlock { Text = UiText.Get("Search project media"), Margin = new Thickness(6, 2, 0, 0) });
            controls.Children.Add(search);
            var view = new CollectionViewSource { Source = projectSources };
            view.Filter += (sender, args) =>
            {
                var item = args.Item as ProjectSource;
                args.Accepted = item != null && item.Path.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
            };
            search.TextChanged += (sender, args) => view.View.Refresh();
            projectMediaRows = new ListBox { Name = "projectMediaRows", DisplayMemberPath = "Name", ItemsSource = view.View };
            projectMediaRows.SelectionChanged += (sender, args) =>
            {
                var item = projectMediaRows.SelectedItem as ProjectSource;
                if (item != null) projectMediaStatus.Text = item.Path + (File.Exists(item.Path) ? "" : " · " + UiText.Get("Missing"));
            };
            System.Windows.Automation.AutomationProperties.SetName(projectMediaRows, UiText.Get("Project media"));
            projectMediaRows.MouseDoubleClick += (s, e) =>
            { if (ItemsControl.ContainerFromElement(projectMediaRows, e.OriginalSource as DependencyObject) is ListBoxItem) OpenSelectedProjectSource(); };
            projectMediaRows.PreviewKeyDown += (s, e) =>
            { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; OpenSelectedProjectSource(); } };
            project.Children.Add(projectMediaRows);
            tabs.Items.Add(new TabItem { Header = UiText.Get("Project media"), Content = project });
            var library = new TabItem { Header = UiText.Get("Media library") };
            tabs.Items.Add(library);
            tabs.SelectionChanged += (s, e) =>
            {
                if (tabs.SelectedItem != library || library.Content != null) return;
                dockedMediaLibrary = new MediaLibraryWindow(MediaLibrary.DefaultPath, async (path, queueOnly) =>
                {
                    RegisterProjectSource(path);
                    if (queueOnly) await QueueRecordingAsync(path);
                    else OpenProjectSource(path);
                });
                library.Content = dockedMediaLibrary.TakeContentForDock(this);
            };
            return tabs;
        }

        private void ChooseProjectSources()
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = UiText.Get("Add recordings…"), Multiselect = true };
            if (picker.ShowDialog(this) == true) ImportIntoProjectMedia(picker.FileNames);
        }

        private void ImportIntoProjectMedia(IEnumerable<string> paths)
        {
            var valid = paths.Where(RecentRecordings.Ready).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var path in valid) RegisterProjectSource(path);
            if (projectMediaRows != null && valid.Length > 0) projectMediaRows.SelectedItem = projectSources.FirstOrDefault(x =>
                StringComparer.OrdinalIgnoreCase.Equals(x.Path, valid[0]));
            if (projectMediaStatus != null) projectMediaStatus.Text = valid.Length == 0 ? UiText.Get("No finished supported recording was dropped.") :
                UiText.Format("{0} recording(s) added to project media.", valid.Length);
        }

        private void OpenSelectedProjectSource()
        {
            var source = projectMediaRows.SelectedItem as ProjectSource;
            if (source == null) return;
            if (!File.Exists(source.Path))
            {
                projectMediaStatus.Text = UiText.Get("This recording is missing. Relink it from the File menu.");
                return;
            }
            if (mediaReadyToPlay && StringComparer.OrdinalIgnoreCase.Equals(source.Path, currentClip?.filePath))
                ShowDestination(WorkspaceDestination.Editor);
            else OpenProjectSource(source.Path);
        }

        private void RemoveSelectedProjectSource()
        {
            var source = projectMediaRows.SelectedItem as ProjectSource;
            if (source == null) return;
            if (StringComparer.OrdinalIgnoreCase.Equals(source.Path, currentClip?.filePath) ||
                videoClips.Any(clip => StringComparer.OrdinalIgnoreCase.Equals(source.Path, clip.filePath)))
            {
                projectMediaStatus.Text = UiText.Get("This recording is open or used by a queued clip. Remove those references first.");
                return;
            }
            projectSources.Remove(source);
            sourceDrafts.Remove(source.Path);
            updateChangesUnsaved = true;
        }

        private FrameworkElement CreateExportsWorkspace()
        {
            var tabs = new TabControl { Margin = new Thickness(10, 4, 10, 7) };
            dockedExportQueue = new ExportQueueWindow(ExportQueue.Shared);
            dockedExportHistory = new ExportHistoryWindow(ExportHistory.Shared);
            tabs.Items.Add(new TabItem { Header = UiText.Get("Active jobs"), Content = dockedExportQueue.TakeContentForDock(this) });
            tabs.Items.Add(new TabItem { Header = UiText.Get("Completed and history"), Content = dockedExportHistory.TakeContentForDock() });
            return tabs;
        }

        private FrameworkElement CreateSettingsWorkspace()
        {
            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = UiText.Get("Language"), FontSize = 17,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 11, 0, 4) });
            var languages = new WrapPanel();
            uiLanguageSettings.Clear();
            foreach (var language in UiText.AvailableLanguages)
            {
                var choice = new RadioButton { Content = language.NativeName, Margin = new Thickness(0, 0, 14, 5),
                    IsChecked = language.Code == preferredUiLanguage };
                AutomationProperties.SetAutomationId(choice, "settingsUiLanguage-" + language.Code);
                choice.Click += (s, e) => SelectLanguage(language.Code);
                uiLanguageSettings.Add(language.Code, choice);
                languages.Children.Add(choice);
            }
            panel.Children.Add(languages);
            uiLanguageStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4),
                Text = preferredUiLanguage != UiText.Language ? UiText.Get("Restart JVT to apply the selected language.") : "" };
            AutomationProperties.SetLiveSetting(uiLanguageStatus, AutomationLiveSetting.Polite);
            panel.Children.Add(uiLanguageStatus);
            DestinationCommands(panel, "Workspace and playback",
                new[] { "Keyboard shortcuts…", "Playback performance", "_Reset workspace layout" },
                new Action[] { () => ClickWorkspaceMenu(keyboardShortcutsMenu), () => ClickWorkspaceMenu(playbackPerformanceMenu),
                    () => ClickWorkspaceMenu(resetWorkspaceMenu) });
            DestinationCommands(panel, "Files and automation", new[] { "Recent recordings…", "Watch rules…", "Explorer…" },
                new Action[] { ShowRecentRecordings, () => OpenWatchRules(this, null),
                    () => explorerSetupButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)) });
            DestinationCommands(panel, "Export configuration", new[] { "Preset settings…", "Output names…" },
                new Action[] { () => managerWindow?.OpenDockedExportSettings(), () => managerWindow?.OpenDockedOutputNaming() });
            panel.Children.Add(CreateExportNotificationsCheck());
            panel.Children.Add(CreateExportCornerCheck());
            DestinationCommands(panel, "Dependencies and updates", new[] { "FFmpeg setup and repair…", "Check for updates…" },
                new Action[] { () => ClickWorkspaceMenu(ffmpegSetupMenu), () => ClickWorkspaceMenu(checkUpdatesMenu) });
            return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private static void ClickWorkspaceMenu(MenuItem menu) { menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }

        private static void DestinationCommands(Panel host, string title, string[] labels, Action[] commands)
        {
            host.Children.Add(new TextBlock { Text = UiText.Get(title), FontSize = 17, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 11, 0, 4) });
            var row = new WrapPanel();
            for (int i = 0; i < labels.Length; i++) DestinationButton(row, labels[i], commands[i]);
            host.Children.Add(row);
        }

        private static void DestinationButton(Panel panel, string title, Action run)
        {
            var button = new Button { Content = UiText.Get(title), Margin = new Thickness(0, 0, 7, 5), Padding = new Thickness(9, 4, 9, 4) };
            button.Click += (s, e) => run();
            panel.Children.Add(button);
        }
    }
}
